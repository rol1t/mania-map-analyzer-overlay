using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;

namespace ManiaMapAnalyzerOverlay.ReplayAnalysis;

/// <summary>
/// Reads input from mania .osr files using lazer's legacy export format.
/// </summary>
public static class LazerReplayDecoder
{
    public static IReadOnlyList<ReplayInputEvent> Decode(byte[] lazerReplayBytes, string? sourcePrecision = null)
    {
        var replay = Read(lazerReplayBytes);
        return sourcePrecision is null ? replay.InputEvents : DecodeFrameString(replay.FrameData, sourcePrecision);
    }

    public static StableOsrReplay Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 5 || bytes[0] != 3 || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(1)) < 30_000_000)
        {
            throw new ReplayUnsupportedException("The replay is not an osu!lazer mania .osr file.");
        }

        return StableOsrReplayReader.ReadLazer(bytes);
    }

    internal static IReadOnlyList<ReplayInputEvent> DecodeFrameString(string text, string sourcePrecision = "lazer.osr.frames")
    {
        var time = 0;
        var frames = new List<(int mapTimeMs, int keyMask)>();
        foreach (var token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = token.Split('|');
            if (parts.Length != 4 || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out var delta))
            {
                throw new ReplayCorruptException("Invalid osu!lazer replay frame.");
            }

            if (delta == -12345)
            {
                continue;
            }

            // Mania's compatibility export stores the button mask in the legacy X coordinate.
            if (!double.TryParse(parts[1], CultureInfo.InvariantCulture, out var keys) ||
                keys is < 0 or >= (1 << 18) || keys != Math.Truncate(keys) || (frames.Count > 0 && delta < 0))
            {
                throw new ReplayCorruptException("Invalid osu!lazer mania replay mask or time.");
            }

            time = checked(time + delta);
            frames.Add((time, (int)keys));
        }

        return ReplayKeyMask.DecodeTransitions(frames, sourcePrecision);
    }

    public static ReplayDiagnostic CreateUnsupportedDiagnostic(string? clientVersion = null, string? mods = null)
    {
        return new ReplayDiagnostic(
            ReplayDiagnosticSeverity.Error,
            "replay.lazer_not_supported",
            $"Lazer replay ingestion requires fixtures for client '{clientVersion ?? "unknown"}' mods '{mods ?? "none"}'.",
            properties: new Dictionary<string, string>
            {
                ["clientVersion"] = clientVersion ?? string.Empty,
                ["mods"] = mods ?? string.Empty
            }.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase));
    }
}

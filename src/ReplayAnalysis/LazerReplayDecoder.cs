using System.Buffers.Binary;
using System.Collections.Immutable;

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

    internal static IReadOnlyList<ReplayInputEvent> DecodeFrameString(string text, string sourcePrecision = "lazer.osr.frames") =>
        StableReplayDecoder.DecodeManiaFrames(text, sourcePrecision);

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

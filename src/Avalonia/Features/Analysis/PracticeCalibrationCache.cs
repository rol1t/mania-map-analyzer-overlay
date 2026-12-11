using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class PracticeCalibrationCache
{
    private static readonly ConditionalWeakTable<IReadOnlyList<Play>,
        ConcurrentDictionary<(string Player, string Calculator, string Model), Lazy<Task<PracticeCalibration?>>>> _cache = new();

    internal static Task<PracticeCalibration?> For(IReadOnlyList<Play> archive, string player, string version, CancellationToken token)
    {
        var key = (player.ToUpperInvariant(), version, PracticeCalibration.ModelVersion);
        var scopes = _cache.GetValue(archive, static _ => new());
        var entry = scopes.GetOrAdd(key, _ => new(() => FitAsync(archive, player, version)));
        return entry.Value.WaitAsync(token);
    }

    private static async Task<PracticeCalibration?> FitAsync(IReadOnlyList<Play> archive, string player, string version)
    {
        try
        {
            // Let a batch of newly imported scores settle before reading their cached chart data.
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            var plays = archive.Where(play => play.Replay is { } replay && LocalLibrary.OsuMania.Includes(replay.Source) &&
                string.Equals(replay.Player, player, StringComparison.OrdinalIgnoreCase) && play.Keys == 4).ToArray();
            if (!plays.Any(play => play.Passed == false))
            {
                return null;
            }
            return (await PracticeCalibrationArchive.FitAsync(plays, null, version, CancellationToken.None).ConfigureAwait(false)).Model;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AppLogger.Warning("Calibrating local practice", exception.Message);
            return null;
        }
    }
}

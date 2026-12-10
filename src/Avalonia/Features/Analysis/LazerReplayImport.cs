using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal readonly record struct LocalPreparationIssues(int Missing = 0, int Unsupported = 0, int Unreadable = 0)
{
    public static LocalPreparationIssues operator +(LocalPreparationIssues left, LocalPreparationIssues right) =>
        new(left.Missing + right.Missing, left.Unsupported + right.Unsupported, left.Unreadable + right.Unreadable);
}

internal sealed record ReplayImportProgress(int Total, int Processed = 0, int Cached = 0, int Skipped = 0,
    LocalPreparationIssues Issues = default)
{
    public int Done => Processed + Cached + Skipped;
}

internal static class LazerReplayImport
{
    internal static readonly Lazy<string> InstalledVersion = new(() => LocalAnalysisVersions.Installed.Value.Replay);

    internal static async Task<ReplayImportProgress> RunAsync(IReadOnlyList<IndexedLazerReplay> libraryScores, string player,
        LazerLibrary library, PlayMsdHistory history, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        string version, IProgress<ReplayImportProgress> progress, CancellationToken token)
    {
        var selected = libraryScores.Where(score => string.Equals(score.Player, player, StringComparison.OrdinalIgnoreCase)).ToArray();
        var status = new ReplayImportProgress(selected.Length);
        progress.Report(status);
        var scorer = new LazerPlayRating(library, history, calculate);
        foreach (var replay in selected)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = await scorer.ImportAsync(replay, version, token).ConfigureAwait(false);
                status = result switch
                {
                    "tracker.score_saved" or "tracker.score_superseded" => status with { Processed = status.Processed + 1 },
                    "tracker.replay_cached" => status with { Cached = status.Cached + 1 },
                    "tracker.local_chart_missing" or "tracker.score_map_changed" => status with
                    {
                        Skipped = status.Skipped + 1,
                        Issues = status.Issues + new LocalPreparationIssues(Missing: 1)
                    },
                    "tracker.score_unrated" => status with
                    {
                        Skipped = status.Skipped + 1,
                        Issues = status.Issues + new LocalPreparationIssues(Unsupported: 1)
                    },
                    _ => status with { Skipped = status.Skipped + 1 }
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or
                System.Text.Json.JsonException or ReplayAnalysisException or System.Runtime.InteropServices.COMException ||
                ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                AppLogger.Warning("Analyzing a local replay", $"Score {replay.Id}.", ex);
                status = status with
                {
                    Skipped = status.Skipped + 1,
                    Issues = status.Issues + new LocalPreparationIssues(Unreadable: 1)
                };
            }
            progress.Report(status);
        }
        return status;
    }
}

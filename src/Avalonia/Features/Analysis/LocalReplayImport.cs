using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class LocalReplayImport : IDisposable
{
    private readonly ExternalHistory? _external;
    private readonly LazerLibrary? _lazer;
    private readonly IReadOnlyList<IndexedLazerReplay> _entries = [];

    internal LocalReplayImport(LocalLibrary selected, CancellationToken token, OsuDataLocations? locations = null)
    {
        var game = selected == LocalLibrary.Etterna ? LocalGame.Etterna : LocalGame.Stable;
        var osu = selected == LocalLibrary.OsuMania ? locations ?? OsuDataLocations.Resolve([]) : null;
        var root = osu is null ? LocalGames.Root(game) : osu.Stable;
        if (root is not null)
        {
            _external = new ExternalHistory(game, root, token);
        }
        if (osu?.OpenLazer() is { } library)
        {
            _lazer = library;
            try
            {
                _entries = _lazer.ListReplays(token);
            }
            catch
            {
                _lazer.Dispose();
                throw;
            }
        }
        Players = _entries.Select(e => e.Player).Concat(_external?.Attempts.Select(a => a.Player) ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal string[] Players
    {
        get;
    }

    internal async Task<ReplayImportProgress> RunAsync(string player, PlayMsdHistory history,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        IProgress<ReplayImportProgress> progress, CancellationToken token)
    {
        bool IsPlayer(string name) => string.Equals(name, player, StringComparison.OrdinalIgnoreCase);
        var external = _external?.Attempts.Where(a => IsPlayer(a.Player)).ToArray() ?? [];
        var total = _entries.Count(e => IsPlayer(e.Player)) + external.Length;
        var done = new ReplayImportProgress(total);
        ReplayImportProgress Combine(ReplayImportProgress part) => new(total, done.Processed + part.Processed,
            done.Cached + part.Cached, done.Skipped + part.Skipped, done.Issues + part.Issues);
        var combined = new ImportProgress(part => progress.Report(Combine(part)));
        if (_lazer is not null)
        {
            done = await LazerReplayImport.RunAsync(_entries, player, _lazer, history, calculate,
                LazerReplayImport.InstalledVersion.Value, combined, token).ConfigureAwait(false) with
            {
                Total = total
            };
        }
        if (_external is not null && external.Length > 0)
        {
            var cache = LazerChartCache.OpenInstalled();
            var part = await _external.ImportAsync(external, history, (input, ct) => cache.CalculateAsync(input, calculate, ct), combined, token).ConfigureAwait(false);
            done = Combine(part);
        }
        return done;
    }

    public void Dispose() => _lazer?.Dispose();

    private sealed class ImportProgress(Action<ReplayImportProgress> report) : IProgress<ReplayImportProgress>
    {
        public void Report(ReplayImportProgress value) => report(value);
    }
}

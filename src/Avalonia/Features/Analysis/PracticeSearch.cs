using System.Diagnostics;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record PracticeSearchResult(int Done, int Total, int Skipped, CatalogChart[] Batch, LocalPreparationIssues Issues = default);

internal static class PracticeSearch
{
    internal static async Task RunAsync(LocalLibrary selected,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>>? calculate,
        IProgress<PracticeSearchResult> progress, CancellationToken token, bool farm, bool includeFarmCache = false,
        Action<InstalledChart>? installed = null, OsuDataLocations? locations = null, bool prepareFarm = false)
    {
        if (selected == LocalLibrary.Etterna)
        {
            var root = LocalGames.Root(LocalGame.Etterna) ?? throw new DirectoryNotFoundException("Etterna");
            var charts = new EtternaLibrary(root).Charts(token);
            progress.Report(new(charts.Count, charts.Count, 0, charts.ToArray()));
            return;
        }

        var osu = locations ?? OsuDataLocations.Resolve([]);
        var stable = osu.Stable is { } stableRoot
            ? new StableLibrary(stableRoot).ReadCharts(token) : new Dictionary<string, StableChart>(StringComparer.OrdinalIgnoreCase);
        using var lazer = osu.OpenLazer();
        var maps = (lazer?.ListPracticeCharts(token) ?? []).Concat(stable.Values.Select(s => s.Chart))
            .Where(chart => !farm || chart.AwardsPp && chart.OnlineId > 0)
            .DistinctBy(chart => chart.Md5 is { Length: 32 } md5 ? md5 : chart.Hash, StringComparer.OrdinalIgnoreCase).ToArray();
        await ScanAsync(maps, async (chart, ct) =>
        {
            installed?.Invoke(chart);
            async Task<byte[]?> Read(CancellationToken t)
            {
                var content = await (chart.FromStable
                    ? StableLibrary.ReadChartAsync(stable[chart.Hash], t) : lazer!.ReadChartAsync(chart.Hash, t)).ConfigureAwait(false);
                return content ?? (prepareFarm ? throw new FileNotFoundException("The installed map file is unavailable.") : null);
            }
            if (farm)
            {
                return await PracticeChartCatalog.ReadAsync(chart.Hash, 1, Read, calculate, ct, farm: true);
            }
            var data = await PracticeChartCatalog.ReadAsync(chart.Hash, 1, Read, prepareFarm ? calculate : null, ct,
                includeNoteType: calculate is not null);
            if ((prepareFarm || includeFarmCache || data is null) && chart.AwardsPp && chart.OnlineId > 0)
            {
                var variants = await PracticeChartCatalog.ReadAsync(chart.Hash, 1, Read, prepareFarm ? calculate : null, ct, farm: true);
                if (variants is not null)
                {
                    return data is null ? variants : data with
                    {
                        Farm = variants.Farm
                    };
                }
            }
            return data ?? (calculate is null ? null : await PracticeChartCatalog.ReadAsync(chart.Hash, 1, Read, calculate, ct, includeNoteType: true));
        }, progress, token);
    }

    internal static async Task ScanAsync(IReadOnlyList<InstalledChart> maps,
        Func<InstalledChart, CancellationToken, Task<PracticeChartData?>> read, IProgress<PracticeSearchResult> progress, CancellationToken token)
    {
        var batch = new List<CatalogChart>();
        var skipped = 0;
        var issues = new LocalPreparationIssues();
        progress.Report(new(0, maps.Count, 0, []));
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < maps.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var chart = maps[i];
            try
            {
                var data = await read(chart, token).ConfigureAwait(false);
                if (data is null)
                {
                    skipped++;
                }
                else
                {
                    batch.Add(new(chart, data));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException or
                ReplayAnalysisException or System.Text.Json.JsonException
                || ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                skipped++;
                issues += ex is FileNotFoundException ? new(Missing: 1) : new(Unreadable: 1);
                AppLogger.Warning("Reading a practice chart", chart.Title, ex);
            }
            if (clock.ElapsedMilliseconds >= 750 || i + 1 == maps.Count)
            {
                progress.Report(new(i + 1, maps.Count, skipped, batch.ToArray(), issues));
                batch.Clear();
                clock.Restart();
            }
        }
    }
}

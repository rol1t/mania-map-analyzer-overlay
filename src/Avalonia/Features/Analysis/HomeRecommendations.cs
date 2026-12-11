using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record HomePracticeContext(LocalProgressReport? Report, string? Player, int Keys,
    bool OnlyClearable, bool ExcludeSv, PpRange FarmRange, double? Rate, HomeAttemptHistory? Attempts = null,
    int? FarmKeys = null, int? TrainingKeys = null, SetupPracticeFilters? FarmFilters = null, SetupPracticeFilters? TrainingFilters = null,
    bool Personalize = true, bool UseCatalogFarmKeys = false, FarmTarget? Target = null, PracticeCalibration? Calibration = null,
    bool ExcludeClearedWarmup = false, bool ExcludeClearedPass = false);

internal sealed record HomeAttemptDelta(double? MsdPercent, double? AccuracyPoints)
{
    internal static HomeAttemptDelta? Between(Play current, Play? previous)
    {
        if (previous is null)
        {
            return null;
        }

        double? msdPercent = current.Msd is double currentMsd && previous.Msd is double previousMsd && previousMsd > 0
            ? (currentMsd - previousMsd) / previousMsd * 100
            : null;
        var accuracyPoints = (current.Accuracy - previous.Accuracy) * 100;
        return new(msdPercent, accuracyPoints);
    }
}

internal sealed class HomeCatalog : IProgress<PracticeSearchResult>
{
    private readonly List<CatalogChart> _charts = [];
    private readonly Dictionary<string, string> _art = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<HomeCatalog> ReadAsync(LocalLibrary library, CancellationToken token, OsuDataLocations? locations = null)
    {
        var catalog = new HomeCatalog();
        await PracticeSearch.RunAsync(library, null, catalog, token, farm: false, includeFarmCache: true,
            installed: chart => catalog.IndexArtwork(chart, chart.Cover ?? chart.BeatmapFile), locations: locations).ConfigureAwait(false);
        return catalog;
    }

    void IProgress<PracticeSearchResult>.Report(PracticeSearchResult batch)
    {
        _charts.AddRange(batch.Batch);
        foreach (var entry in batch.Batch)
        {
            if (entry.Simfile is not null)
            {
                IndexArtwork(entry.Chart, Artwork(entry));
            }
        }
    }

    private void IndexArtwork(InstalledChart chart, string? art)
    {
        if (art is null)
        {
            return;
        }
        _art[chart.Hash] = art;
        if (!string.IsNullOrWhiteSpace(chart.Md5))
        {
            _art[chart.Md5] = art;
        }
        if (chart.OnlineId > 0)
        {
            _art[chart.OnlineId.ToString(System.Globalization.CultureInfo.InvariantCulture)] = art;
        }
    }

    internal static string? Artwork(CatalogChart entry) => entry.Chart.Cover ?? entry.Chart.BeatmapFile ?? entry.Simfile?.Path;
    internal string? FindArtwork(string id) => _art.GetValueOrDefault(id) ??
        (id.StartsWith("etterna-", StringComparison.Ordinal) ? _art.GetValueOrDefault(id["etterna-".Length..]) :
        id.StartsWith("local-", StringComparison.Ordinal) ? _art.GetValueOrDefault(id[6..]) : null);

    internal string? FindArtwork(LocalGameFrame frame) =>
        (frame.FileHash is { } hash ? FindArtwork(hash) : null) ??
        (frame.BeatmapChecksum is { } checksum ? FindArtwork(checksum) : null) ?? FindArtwork(frame.View.Beatmap.Id);

    internal HomePools Recommend(HomePracticeContext context, LocalLibrary library)
    {
        var report = context.Personalize ? context.Report : null;
        var history = context.Personalize ? context.Attempts : null;
        var clearHistory = context.Attempts;
        PracticeSuggestion[] Select(PracticeCategory category, int keys, SetupPracticeFilters? filters = null,
            bool excludeCleared = false) =>
            PracticeAdvisor.Recommend(_charts, keys == context.Keys ? report?.Profile : null, history,
                keys, category, onlyClearable: false, context.ExcludeSv, filters: filters)
                .Where(map => !excludeCleared || clearHistory?.HasClear(map.Entry.Chart) != true)
                .Select(map => PracticeAdvisor.DescribeSuggestion(map, keys == context.Keys ? report?.Profile : null, history,
                    context.Personalize ? context.Calibration : null)).ToArray();
        var farmKeys = context.FarmKeys ?? (context.UseCatalogFarmKeys ? PracticeAdvisor.DefaultFarmKeys(_charts) : context.Keys);
        var farmReport = farmKeys == context.Keys ? report : null;
        FarmSelection? farm = null;
        if (library == LocalLibrary.OsuMania)
        {
            var candidates = PracticeAdvisor.PrepareFarm(_charts, farmReport?.Profile, farmKeys, context.OnlyClearable,
                context.ExcludeSv, context.Rate, playerDans: new(farmReport?.Rc, farmReport?.Ln),
                filters: context.FarmFilters, accuracyHistory: farmReport?.FarmAccuracy);
            farm = context.Target is { } target ? PracticeAdvisor.SelectFarmTarget(candidates, target.Pp)
                : PracticeAdvisor.SelectFarm(candidates, context.FarmRange);
            farm = farm with
            {
                Maps = farm.Maps.Select(map => PracticeAdvisor.DescribeSuggestion(map, farmReport?.Profile, history,
                    context.Personalize ? context.Calibration : null)).ToArray()
            };
        }
        return new(Select(PracticeCategory.Warmup, context.Keys, excludeCleared: context.ExcludeClearedWarmup), farm,
            Select(PracticeCategory.FirstPass, context.TrainingKeys ?? context.Keys,
                context.TrainingFilters is { } training ? training with
                {
                    BrowseWithoutRating = false
                } : null, context.ExcludeClearedPass));
    }
}

internal sealed record HomePools(PracticeSuggestion[] Warmup, FarmSelection? Farm, PracticeSuggestion[] Pass);

// A shelf deals ranked maps first. Later rolls prefer unseen maps, excluding the current set when possible.
internal sealed class HomeShelfSelection
{
    private PracticeSuggestion[] _pool = [];
    private readonly Dictionary<string, long> _seen = new(StringComparer.OrdinalIgnoreCase);
    private string[] _visible = [];
    private long _round;
    internal bool CanRoll => _pool.Length > _visible.Length;
    internal IReadOnlyList<PracticeSuggestion> Visible { get; private set; } = [];
    private static string Id(PracticeSuggestion map) => map.Entry.Chart.Hash;

    internal void Update(IEnumerable<PracticeSuggestion> ranked, int count)
    {
        _pool = ranked.DistinctBy(Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var byId = _pool.ToDictionary(Id, StringComparer.OrdinalIgnoreCase);
        var limit = Math.Clamp(count, 1, 3);
        var keep = _visible.Where(byId.ContainsKey).Select(key => byId[key]);
        Show(keep.Concat(_pool).DistinctBy(Id, StringComparer.OrdinalIgnoreCase).Take(limit).ToArray());
    }

    internal void Roll()
    {
        if (CanRoll)
        {
            Show(_pool.OrderBy(map => _visible.Contains(Id(map), StringComparer.OrdinalIgnoreCase))
                .ThenBy(map => _seen.GetValueOrDefault(Id(map))).ThenBy(_ => Random.Shared.Next()).Take(_visible.Length).ToArray());
        }
    }

    private void Show(PracticeSuggestion[] maps)
    {
        Visible = maps;
        var ids = maps.Select(Id).ToArray();
        if (ids.SequenceEqual(_visible, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }
        _visible = ids;
        _round++;
        foreach (var key in ids)
        {
            _seen[key] = _round;
        }
    }
}

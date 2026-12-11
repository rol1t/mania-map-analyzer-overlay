using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class PracticeCalibrationArchive
{
    private const int ProfileStride = 128;

    internal static async Task<PracticeCalibrationFit> FitAsync(IReadOnlyList<Play> plays, IReadOnlyList<CatalogChart>? catalog,
        string calculatorVersion, CancellationToken token, bool measureExtensions = false,
        Func<string, double, CancellationToken, Task<PracticeChartData?>>? readCached = null,
        Action<PracticeCalibrationObservation, PracticeProbability?>? trace = null)
    {
        readCached ??= ReadCachedAsync;
        var knownFamilies = new HashSet<string>(StringComparer.Ordinal);
        var rows = await ObservationsAsync(plays, catalog, calculatorVersion, readCached, knownFamilies, token).ConfigureAwait(false);
        var fit = PracticeCalibrationEvaluation.Fit(rows, token, trace, measureExtensions);
        fit.Model.IncludeArchiveFamilies(knownFamilies);
        return fit;
    }

    internal static PracticeCalibrationFeatures? Features(AttemptVariant? variant, string song, PracticeEstimate estimate,
        PracticeChartData data, double? lengthMs, RatingProfile? profile = null, double? strongMedian = null)
    {
        if (variant is not { } key || !Supports(key.Conditions) || !double.IsFinite(estimate.Margin) || data.Vibro is not null)
        {
            return null;
        }
        var family = Family(song, key.Revision);
        var rate = key.Conditions.RateTicks / (double)AttemptConditions.NormalRate;
        var peak = data.Skills?.Max();
        var secondary = profile is { Skills.Length: 7 } && data.Skills is { Length: 7 } demands && peak > 0
            ? Enumerable.Range(0, demands.Length).Where(i => demands[i] >= peak.Value * .7)
                .Select(i => (double?)(profile.Skills[i] - demands[i])).Order().Skip(1).FirstOrDefault()
            : null;
        return new(family, key, estimate.Margin, estimate.Skill,
            lengthMs > 0 ? lengthMs / (1000 * rate) : null, data.HoldRatio,
            data.ScrollVelocity?.Level, secondary, strongMedian - peak);
    }

    private static async Task<List<PracticeCalibrationObservation>> ObservationsAsync(IReadOnlyList<Play> archive,
        IReadOnlyList<CatalogChart>? catalog, string calculatorVersion,
        Func<string, double, CancellationToken, Task<PracticeChartData?>> readCached, HashSet<string> knownFamilies,
        CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var plays = archive.Where(play => play.Keys == 4 && play.CapturedAt <= now && play.Replay is { Source: "lazer" or "stable" })
            .DistinctBy(play => play.Replay!.Id).OrderBy(play => play.CapturedAt).ThenBy(play => play.Replay!.Id);
        var entries = new Dictionary<string, CatalogChart>(StringComparer.OrdinalIgnoreCase);
        if (catalog is not null)
        {
            foreach (var entry in catalog)
            {
                entries.TryAdd(entry.Chart.Hash, entry);
                if (!string.IsNullOrWhiteSpace(entry.Chart.Md5))
                {
                    entries.TryAdd(entry.Chart.Md5, entry);
                }
            }
        }
        var cache = new Dictionary<(string Revision, int Rate), PracticeChartData?>();
        var observations = new List<PracticeCalibrationObservation>();
        var profileRecords = new List<Play>();
        var profileCharts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var strongCharts = new Dictionary<string, double>(StringComparer.Ordinal);
        RatingProfile? profile = null;
        double? strongMedian = null;
        var previousProfileCount = -ProfileStride;
        foreach (var batch in plays.GroupBy(play => play.CapturedAt))
        {
            token.ThrowIfCancellationRequested();
            if (profileCharts.Count >= PracticeAdvisor.MinimumCharts && profileRecords.Count - previousProfileCount >= ProfileStride)
            {
                profile = EtternaPlayerRating.Current(profileRecords, calculatorVersion);
                previousProfileCount = profileRecords.Count;
                var sorted = strongCharts.Values.Order().ToArray();
                strongMedian = sorted.Length < PracticeAdvisor.MinimumCharts ? null
                    : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
            }

            var recentFamilies = new HashSet<string>(StringComparer.Ordinal);
            var strongAtCut = new List<(string Family, double Peak)>();
            foreach (var play in batch)
            {
                token.ThrowIfCancellationRequested();
                var replay = play.Replay!;
                var rawHash = AttemptVariant.NormalizeHash(replay.ChartHash);
                var variant = AttemptVariant.For(play);
                var dataKey = variant?.Revision ?? rawHash;
                var entry = rawHash is not null ? entries.GetValueOrDefault(rawHash) : null;
                if (entry is null && dataKey is not null && entries.GetValueOrDefault(dataKey) is { } related &&
                    (!AttemptVariant.IsHash(rawHash, 64) || !AttemptVariant.IsHash(related.Chart.Hash, 64) ||
                     rawHash!.Equals(related.Chart.Hash, StringComparison.OrdinalIgnoreCase)))
                {
                    entry = related;
                }
                var song = entry?.Chart.Song ?? SongFromReplayTitle(replay.Title);
                var family = Family(song, dataKey ?? replay.Id.ToString("N"));
                recentFamilies.Add(family);
                if (variant is not { } key || !Supports(key.Conditions) || play.IsVibro == true || replay.HasVibroTitle ||
                    profile is not { Charts: >= PracticeAdvisor.MinimumCharts })
                {
                    continue;
                }

                var rate = key.Conditions.RateTicks;
                var revision = entry?.Chart.Hash ?? rawHash ?? key.Revision;
                var data = (entry is null ? null : AtRate(entry, rate)) ?? await CachedAsync(revision, rate, play.Rate).ConfigureAwait(false);
                if (data is null && rawHash is not null && !revision.Equals(rawHash, StringComparison.OrdinalIgnoreCase))
                {
                    data = await CachedAsync(rawHash, rate, play.Rate).ConfigureAwait(false);
                }
                if (data is not { Vibro: null, Skills: { Length: 7 } skills } || PracticeAdvisor.Estimate(profile, skills) is not { } estimate)
                {
                    continue;
                }
                variant = new AttemptVariant(AttemptVariant.NormalizeHash(entry?.Chart.Hash) ??
                    (AttemptVariant.IsHash(rawHash, 64) ? rawHash! : key.Revision), key.Conditions);
                var features = Features(variant, song, estimate, data, entry?.Chart.LengthMs, profile, strongMedian);
                if (features is null)
                {
                    continue;
                }

                var accuracy = play.Passed == true ? AttemptOutcomes.StableAccuracy(play) : null;
                observations.Add(new(replay.Id, play.CapturedAt, features.Value, play.Passed, accuracy,
                    knownFamilies.Contains(family)));
                if (accuracy >= .95)
                {
                    strongAtCut.Add((family, skills.Max()));
                }
            }
            // Publish the whole timestamp batch after prediction, including for prefix-derived skills.
            foreach (var play in batch)
            {
                if (play.Passed == true && play.Replay!.Calculator == calculatorVersion && play.Profile is { IsValid: true })
                {
                    profileCharts.Add(LocalProgressReport.ChartKey(play));
                    profileRecords.Add(play);
                }
            }
            knownFamilies.UnionWith(recentFamilies);
            foreach (var (family, peak) in strongAtCut)
            {
                strongCharts[family] = Math.Max(peak, strongCharts.GetValueOrDefault(family));
            }
        }
        return observations;

        async Task<PracticeChartData?> CachedAsync(string revision, int rate, double actualRate)
        {
            if (!cache.TryGetValue((revision, rate), out var data))
            {
                data = await readCached(revision, actualRate, token).ConfigureAwait(false);
                cache[(revision, rate)] = data;
            }
            return data;
        }
    }

    private static string Family(string song, string revision) => string.IsNullOrWhiteSpace(song)
        ? revision
        : song.Trim().Replace(" — ", " – ", StringComparison.Ordinal).Replace(" - ", " – ", StringComparison.Ordinal).ToUpperInvariant();

    private static string SongFromReplayTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "";
        }
        var separator = title.LastIndexOf(" [", StringComparison.Ordinal);
        return separator > 0 && title.EndsWith(']') ? title[..separator] : title;
    }

    private static bool Supports(AttemptConditions conditions) => conditions.Keys == 4 && conditions.SettingsKey is null &&
        conditions.Client is "stable" or "lazer" && conditions.Mods is "" or "MR" or "DT" or "HT" or "DT,MR" or "HT,MR";

    private static PracticeChartData? AtRate(CatalogChart chart, int rate) => rate == AttemptConditions.NormalRate
        ? chart.Data.Skills is { Length: 7 } ? chart.Data : null :
        chart.Data.Farm?.FirstOrDefault(variant => (int)Math.Round(variant.Rate * AttemptConditions.NormalRate, MidpointRounding.AwayFromZero) == rate) is { } selected
            ? selected.Data with
            {
                HoldRatio = selected.HoldRatio
            } : null;

    private static async Task<PracticeChartData?> ReadCachedAsync(string hash, double rate, CancellationToken token)
    {
        static Task<byte[]?> NoRead(CancellationToken _) => Task.FromResult<byte[]?>(null);
        var data = await PracticeChartCatalog.ReadAsync(hash, rate, NoRead, null, token).ConfigureAwait(false);
        if (data is null && rate is 1 or .75 or 1.5)
        {
            var farm = await PracticeChartCatalog.ReadAsync(hash, 1, NoRead, null, token, farm: true).ConfigureAwait(false);
            data = rate == 1 ? farm : farm?.Farm?.FirstOrDefault(item => item.Rate == rate) is { } match
                ? match.Data with
                {
                    HoldRatio = match.HoldRatio
                } : null;
        }
        return data;
    }
}

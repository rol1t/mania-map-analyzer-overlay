using System.Globalization;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal enum PracticeCategory
{
    Stretch, Clearable, Farm, Warmup, FirstPass
}
internal sealed record Simfile(string Path, string Difficulty);
internal sealed record CatalogChart(InstalledChart Chart, PracticeChartData Data, Simfile? Simfile = null);
internal readonly record struct FarmPlayerDans(RankEstimate? Rc, RankEstimate? Ln)
{
    internal bool HasRating => Rc?.NumericValue is not null || Ln?.NumericValue is not null;
}

internal sealed record FarmDanMatch(string Chart, string Player, double Margin);
internal sealed record PracticeSuggestion(CatalogChart Entry, PracticeEstimate? Estimate, double Weight, FarmVariant? Variant = null,
    double? Pp = null, FarmDanMatch? Dan = null, decimal? PpAccuracy = null, double FullAccuracyPp = 0, bool StretchScore = false,
    MapPracticeSnapshot? PersonalPractice = null)
{
    internal string? Tier
    {
        get
        {
            if (Variant is not null && Dan is null)
            {
                return null;
            }
            return Dan?.Margin is < 0 && Estimate?.Tier == "clearable" ? "passable" : Estimate?.Tier;
        }
    }
}

internal sealed record FarmSelection(PracticeSuggestion[] Maps, PpRange? Available, int? MinimumTargetPp = null,
    PracticeSuggestion? Best = null);
internal sealed record FarmCandidates(PracticeSuggestion[] Ranked, PpRange? Available, PracticeSuggestion? BestTarget);

internal static class PracticeAdvisor
{
    public const int MinimumCharts = 3;
    private const double PassableMargin = -2;
    private const double TargetMsdHeadroom = 0.5;

    internal static int DefaultFarmKeys(IEnumerable<CatalogChart> catalog) =>
        catalog.Where(entry => entry.Chart.AwardsPp && entry.Chart.OnlineId > 0 && entry.Data.Farm is { Length: > 0 } &&
                entry.Data.Vibro is null)
            .GroupBy(entry => entry.Chart.Keys).OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key).FirstOrDefault()?.Key ?? 4;

    // Margin is measured on MinaCalc 527's skill scale. Only substantial chart demands constrain a prediction.
    internal static PracticeEstimate? Estimate(RatingProfile? profile, double[]? demands)
    {
        if (profile is not { Charts: >= MinimumCharts, Skills.Length: 7 } || profile.Skills.Any(value => !float.IsFinite(value)) ||
            demands is not { Length: 7 } ||
            demands.Any(n => !double.IsFinite(n) || n < 0) || demands.Max() is not > 0)
        {
            return null;
        }

        var threshold = 0.7 * demands.Max();
        var limiting = Enumerable.Range(0, demands.Length).Where(i => demands[i] >= threshold)
            .MinBy(i => profile.Skills[i] - demands[i]);
        var margin = profile.Skills[limiting] - demands[limiting];
        return new(margin >= 1 ? "clearable" : margin >= PassableMargin ? "passable" : "dont-even-try",
            margin, EtternaPlayerRating.SkillNames[limiting]);
    }

    internal static string? MainSkill(PracticeChartData data)
    {
        if (data.Skills is not { Length: 7 } skills || skills.Any(n => !double.IsFinite(n) || n < 0) || skills.Max() <= 0)
        {
            return null;
        }
        return EtternaPlayerRating.SkillNames[Array.IndexOf(skills, skills.Max())];
    }

    internal static bool ClearedAtNormalRate(ProgressChart chart) => chart.Attempts.Any(AttemptOutcomes.ClearedAtNormalRate);

    internal static PracticeSuggestion[] Recommend(IEnumerable<CatalogChart> catalog, RatingProfile? profile,
        HomeAttemptHistory? history, int keys, PracticeCategory category, bool onlyClearable, bool excludeSv,
        PpRange? ppRange = null, bool lazer = true, double? farmRate = null, FarmPlayerDans playerDans = default,
        SetupPracticeFilters? filters = null)
    {
        if (category == PracticeCategory.Farm)
        {
            return FindFarm(catalog, profile, keys, onlyClearable, excludeSv, ppRange ?? PpRange.Default, farmRate,
                lazer, playerDans, filters).Maps;
        }

        var candidates = new List<PracticeSuggestion>();
        foreach (var entry in catalog)
        {
            var chart = entry.Chart;
            var data = entry.Data;
            if (chart.Keys != keys || data.Vibro is not null || data.Msd is not > 0 ||
                (excludeSv && data.ScrollVelocity?.Level != "none") ||
                filters?.Includes(entry, data.Msd, 1, data.Farm?.FirstOrDefault(v => v.Rate == 1)?.HoldRatio ?? data.HoldRatio, MainSkill(data)) == false)
            {
                continue;
            }

            var forecast = keys == 4 ? Estimate(profile, data.Skills) : null;
            if (onlyClearable && forecast?.Tier != "clearable")
            {
                continue;
            }

            var attempts = category is PracticeCategory.FirstPass or PracticeCategory.Clearable
                ? history?.Read(chart, 1, "NM") : null;
            double? weight = category switch
            {
                PracticeCategory.FirstPass when forecast?.Tier == "passable" && attempts?.HasPass != true
                    => Math.Abs(forecast.Margin + 0.5),
                PracticeCategory.Stretch when forecast?.Tier == "passable"
                    => Math.Abs(forecast.Margin + 0.5),
                PracticeCategory.Stretch when forecast is null && filters?.BrowseWithoutRating == true => -data.Msd,
                PracticeCategory.Clearable when attempts?.Achievement != AttemptAchievement.Cleared &&
                    attempts?.PointsToClear is { } gap => -1 / (1 + gap),
                PracticeCategory.Clearable when forecast?.Tier == "clearable" && attempts?.Achievement != AttemptAchievement.Cleared
                    => forecast.Margin,
                PracticeCategory.Warmup when forecast?.Margin is >= 2 and <= 7 && chart.LengthMs is > 0 and <= 300000
                    => Math.Abs(forecast.Margin - 4),
                _ => null
            };
            if (weight is { } value)
            {
                candidates.Add(new(entry, forecast, value));
            }
        }
        return Top(candidates);
    }

    internal static PracticeSuggestion DescribeSuggestion(PracticeSuggestion suggestion, RatingProfile? profile, HomeAttemptHistory? history,
        PracticeCalibration? calibration = null)
    {
        var data = suggestion.Variant?.Data ?? suggestion.Entry.Data;
        var rate = suggestion.Variant?.Rate ?? 1;
        var chart = suggestion.Entry.Chart;
        var mods = rate switch
        {
            .75 => chart.FromStable ? "HT" : "DC",
            1.5 => chart.FromStable ? "DT" : "NC",
            _ => "NM"
        };
        var attempts = history?.Read(chart, rate, mods);
        var conditions = AttemptConditions.Create(chart.FromStable ? "stable" : "lazer", chart.Keys, rate, mods);
        var variant = history?.CanonicalVariant(chart.Hash, chart.Md5, conditions);
        var forecast = PracticePersonalization.Predict(calibration, variant, chart.Song, suggestion.Estimate, data, chart.LengthMs, profile);
        return suggestion with
        {
            PersonalPractice = PracticePersonalization.Describe(attempts, suggestion.Estimate, chart.Keys == 4 ? data : null,
                chart.Keys == 4 ? profile : null, forecast: forecast)
        };
    }

    private static IOrderedEnumerable<PracticeSuggestion> Rank(IEnumerable<PracticeSuggestion> candidates) =>
        candidates.OrderBy(c => c.StretchScore).ThenBy(c => c.Dan?.Margin is < 0).ThenBy(c => c.Weight)
            .ThenBy(c => c.Entry.Chart.Title, StringComparer.OrdinalIgnoreCase);

    private static PracticeSuggestion[] Top(IEnumerable<PracticeSuggestion> candidates) => Rank(candidates).Take(24).ToArray();

    internal static FarmSelection FindFarm(IEnumerable<CatalogChart> catalog, RatingProfile? profile, int keys,
        bool onlyClearable, bool excludeSv, PpRange range, double? rate, bool lazer = true,
        FarmPlayerDans playerDans = default, SetupPracticeFilters? filters = null, FarmAccuracyHistory? accuracyHistory = null) =>
        SelectFarm(PrepareFarm(catalog, profile, keys, onlyClearable, excludeSv, rate, lazer, playerDans, filters, accuracyHistory),
            range);

    internal static FarmCandidates PrepareFarm(IEnumerable<CatalogChart> catalog, RatingProfile? profile, int keys,
        bool onlyClearable, bool excludeSv, double? rate, bool lazer = true, FarmPlayerDans playerDans = default, SetupPracticeFilters? filters = null,
        FarmAccuracyHistory? accuracyHistory = null)
    {
        var candidates = new List<PracticeSuggestion>();
        var entries = catalog as IReadOnlyCollection<CatalogChart> ?? catalog.ToArray();
        var reference = accuracyHistory?.ReferenceMsd(entries, keys);
        var minimumPp = int.MaxValue;
        var maximumPp = 0;
        foreach (var entry in entries)
        {
            var chart = entry.Chart;
            if (chart.Keys != keys || !chart.AwardsPp || chart.OnlineId <= 0 || entry.Data.Vibro is not null || entry.Data.Farm is not { } variants)
            {
                continue;
            }
            foreach (var variant in variants)
            {
                if ((rate is null || variant.Rate == rate) &&
                    filters?.Includes(entry, variant.Data.Msd, variant.Rate, variant.HoldRatio, MainSkill(variant.Data)) != false &&
                    ScoreFarmVariant(entry, variant, profile, playerDans, onlyClearable, excludeSv, lazer && !chart.FromStable) is { } candidate &&
                    (!onlyClearable || candidate.Tier == "clearable"))
                {
                    var accuracy = FarmAccuracyHistory.Estimate(accuracyHistory, chart, variant, reference, candidate.Estimate?.Margin);
                    var pp = PpAtAccuracy(candidate.FullAccuracyPp, accuracy);
                    var displayedPp = DisplayPp(pp);
                    if (displayedPp >= 1)
                    {
                        if (!candidate.StretchScore)
                        {
                            minimumPp = Math.Min(minimumPp, displayedPp);
                            maximumPp = Math.Max(maximumPp, displayedPp);
                        }
                        candidates.Add(candidate with
                        {
                            Pp = pp,
                            PpAccuracy = accuracy
                        });
                    }
                }
            }
        }
        var ranked = Rank(candidates).ToArray();
        return new(ranked, maximumPp > 0 ? new PpRange(minimumPp, maximumPp) : null, ranked.MaxBy(map => map.Pp));
    }

    internal static FarmSelection SelectFarm(FarmCandidates candidates, PpRange range) =>
        new(candidates.Ranked.Where(candidate => !candidate.StretchScore && range.Contains(DisplayPp(candidate.Pp!.Value)))
            .Take(24).ToArray(), candidates.Available);

    internal static FarmSelection SelectFarmTarget(FarmCandidates candidates, int minimumPp)
    {
        if (candidates.BestTarget is not { Pp: { } bestPp } best)
        {
            return new([], null);
        }

        var bestDisplayedPp = DisplayPp(bestPp);
        var limit = Math.Clamp(minimumPp, 1, bestDisplayedPp);
        var maps = candidates.Ranked.Where(map => !ReferenceEquals(map, best) && DisplayPp(map.Pp!.Value) >= limit)
            .Take(23).Prepend(best).ToArray();
        return new(maps, new PpRange(1, bestDisplayedPp), limit, best);
    }

    private static double PpAtAccuracy(double perfect, decimal accuracy) => perfect * (double)(Math.Max(0, accuracy - 80m) / 20m);

    internal static int DisplayPp(double pp) => int.CreateSaturating(Math.Round(pp));

    private static PracticeSuggestion? ScoreFarmVariant(CatalogChart entry, FarmVariant variant, RatingProfile? profile,
        FarmPlayerDans playerDans, bool onlyClearable, bool excludeSv, bool lazer)
    {
        var data = variant.Data;
        if (data.Msd is not > 0 || !double.IsFinite(data.Msd.Value) || data.Vibro is not null || (excludeSv && data.ScrollVelocity?.Level != "none") ||
            !double.IsFinite(variant.Stars) || variant.Stars <= 0 || variant.Objects <= 0)
        {
            return null;
        }
        var forecast = Estimate(profile, data.Skills);
        var stretchScore = false;
        if (forecast is { Tier: "dont-even-try" })
        {
            if (onlyClearable || forecast.Margin < PassableMargin - TargetMsdHeadroom)
            {
                return null;
            }
            forecast = forecast with
            {
                Tier = "passable"
            };
            stretchScore = true;
        }

        // ManiaPerformanceCalculator uses custom (320-weighted) accuracy and judged objects.
        var hits = variant.Objects + (lazer ? variant.Holds : 0);
        var pp = 8 * Math.Pow(Math.Max(variant.Stars - 0.15, 0.05), 2.2) *
            (1 + 0.1 * Math.Min(1, hits / 1500d));

        var rc = PlayDanRating.ChartLevel(variant.Rc, entry.Chart.Keys, false);
        var ln = PlayDanRating.ChartLevel(variant.Ln, entry.Chart.Keys, true);
        // A pattern making up at least 15% of the notes needs its own DAN evidence.
        var needsRc = variant.HoldRatio <= 0.85;
        var needsLn = variant.HoldRatio >= 0.15;
        if (!double.IsFinite(variant.HoldRatio) || variant.HoldRatio is < 0 or > 1 ||
            (needsRc && rc is null) || (needsLn && ln is null))
        {
            return null;
        }

        FarmDanMatch? limitingDan = null;
        if (playerDans.HasRating)
        {
            var rcMargin = playerDans.Rc?.NumericValue - rc;
            var lnMargin = playerDans.Ln?.NumericValue - ln;
            if ((needsRc && rcMargin is null) || (needsLn && lnMargin is null))
            {
                return null;
            }
            limitingDan = needsRc && (!needsLn || rcMargin <= lnMargin)
                ? new(variant.Rc!, playerDans.Rc!.Value, Math.Round(rcMargin!.Value, 2))
                : new(variant.Ln!, playerDans.Ln!.Value, Math.Round(lnMargin!.Value, 2));
            if (limitingDan.Margin < -1)
            {
                return null;
            }
        }

        // Keep RC in the cost for mixed charts and add LN demand in proportion to the hold share.
        var danCost = 1 + (Math.Max(0, rc ?? 0) + variant.HoldRatio * Math.Max(0, ln ?? 0)) / 10;
        return new(entry, forecast, -variant.Stars / (data.Msd.Value * danCost), variant, pp, limitingDan, FullAccuracyPp: pp,
            StretchScore: stretchScore);
    }

}

internal sealed class PracticeChartCatalog
{
    private static readonly Lazy<string[]> _practice = new(() => Directories(false));
    private static readonly Lazy<string[]> _farm = new(() => Directories(true));
    private static string[] Directories(bool farm) => LocalAnalysisVersions.Installed.Value.PracticeDirectories(
        Path.Combine(AppPaths.DataDirectory, "practice-charts"), farm);

    internal static async Task<bool?> CachedVibroAsync(string hash, double rate, CancellationToken token)
    {
        static Task<byte[]?> NoRead(CancellationToken _) => Task.FromResult<byte[]?>(null);
        var data = await ReadAsync(hash, rate, NoRead, null, token).ConfigureAwait(false);
        if (data is null && rate is 1 or 0.75 or 1.5)
        {
            var farm = await ReadAsync(hash, 1, NoRead, null, token, farm: true).ConfigureAwait(false);
            data = rate == 1 ? farm : farm?.Farm?.FirstOrDefault(v => v.Rate == rate)?.Data;
        }
        return data?.Vibro is not null ? true : data?.Msd > 0 ? false : null;
    }

    internal static Task<PracticeChartData?> ReadAsync(LazerLibrary library, string hash, double rate,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>>? calculate, CancellationToken token) =>
        ReadAsync(hash, rate, ct => library.ReadChartAsync(hash, ct), calculate, token);

    internal static async Task<PracticeChartData?> ReadAsync(string hash, double rate, Func<CancellationToken, Task<byte[]?>> read,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>>? calculate, CancellationToken token,
        bool farm = false, bool includeNoteType = false)
    {
        if (hash is not { Length: 32 or 64 } || !hash.All(Uri.IsHexDigit) || !double.IsFinite(rate) || rate is < 0.5 or > 2)
        {
            return null;
        }

        var directories = (farm ? _farm : _practice).Value;
        var name = hash.ToUpperInvariant() + "-" + rate.ToString("R", CultureInfo.InvariantCulture) + ".json";
        return await ReadOrCalculateAsync(directories, name, rate, read, calculate, farm, token, includeNoteType).ConfigureAwait(false);
    }

    internal static async Task<PracticeChartData?> ReadOrCalculateAsync(string[] directories, string name, double rate,
        Func<CancellationToken, Task<byte[]?>> read, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>>? calculate,
        bool farm, CancellationToken token, bool includeNoteType = false)
    {
        foreach (var candidate in directories)
        {
            var file = Path.Combine(candidate, name);
            if (await AnalysisCacheFile.ReadAsync<PracticeChartData>(file, token).ConfigureAwait(false) is { } saved)
            {
                if (includeNoteType && saved.HoldRatio is null && await read(token).ConfigureAwait(false) is { } content)
                {
                    saved = AddNoteType(saved, Encoding.UTF8.GetString(content).TrimStart('\uFEFF'));
                    if (saved.HoldRatio.HasValue)
                    {
                        await AnalysisCacheFile.WriteAsync(file, saved, token).ConfigureAwait(false);
                    }
                }
                return saved;
            }
        }
        if (calculate is null)
        {
            return null;
        }

        var bytes = await read(token).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var result = await calculate(new(raw, 0, [], [], 4, 0, null, rate, null,
            PracticeOnly: true, Farm: farm), token).ConfigureAwait(false);
        if (result?.Practice is not { } values)
        {
            return null;
        }

        if (includeNoteType)
        {
            values = AddNoteType(values, raw);
        }
        await AnalysisCacheFile.WriteAsync(Path.Combine(directories[0], name), values, token).ConfigureAwait(false);
        return values;
    }

    private static PracticeChartData AddNoteType(PracticeChartData values, string raw)
    {
        try
        {
            var notes = OsuBeatmapParser.Parse(raw, "practice-catalog").HitObjects;
            if (notes.Length != 0)
            {
                return values with
                {
                    HoldRatio = notes.Count(note => note.IsLongNote) / (double)notes.Length
                };
            }
        }
        catch (ReplayAnalysisException exception)
        {
            AppLogger.Debug("Reading chart note types", exception.Message);
        }
        return values;
    }
}

internal sealed class LocalPracticeProfile
{
    private long _revision = -1;
    private string? _player;
    private LocalLibrary _library;
    private PracticePlayerContext _context = new(null, null, null);

    internal async Task<PracticePlayerContext> GetAsync(PlayMsdHistory history, CancellationToken token, LocalLibrary library = LocalLibrary.OsuMania)
    {
        var revision = PlayMsdHistory.ArchiveRevision;
        var player = history.Player;
        if (_revision == revision && player == _player && library == _library)
        {
            return _context;
        }

        var archive = await history.ReadArchiveAsync(token).ConfigureAwait(false);
        var plays = archive.Where(p => library.Includes(p.Replay?.Source)).ToArray();
        var owner = player;
        if (string.IsNullOrWhiteSpace(owner))
        {
            var owners = plays.Select(p => p.Replay!.Player).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            owner = owners.Length == 1 ? owners[0] : null;
        }
        _context = owner is null ? new(null, null, null) : new(owner, EtternaPlayerRating.Current(plays.Where(p =>
            string.Equals(p.Replay!.Player, owner, StringComparison.OrdinalIgnoreCase)), LazerReplayImport.InstalledVersion.Value),
            HomeAttemptHistory.For(archive, owner, library), archive);
        _library = library;
        _player = player;
        _revision = revision;
        return _context;
    }
}

internal sealed record PracticePlayerContext(string? Owner, RatingProfile? Profile, HomeAttemptHistory? History,
    IReadOnlyList<PlayMsdHistory.PlayResult>? Archive = null);

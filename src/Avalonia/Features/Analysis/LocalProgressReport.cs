using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record ProgressChart(string Title, IReadOnlyList<Play> Attempts, double? BestMsd)
{
    internal string Identity => LocalProgressReport.HistoryChartKey(Attempts[0]);
    internal Play? BestPass
    {
        get;
    } = Attempts.Where(play => play.Passed == true)
        .MaxBy(play => (AttemptOutcomes.Achievement(play), AttemptOutcomes.AchievementAccuracy(play), play.CapturedAt));
}

internal sealed record ProgressDay(DateOnly Date, int Attempts, int Passed, double? MedianMsd, double? BestMsd, double? BestAccuracy);
internal sealed record LocalProgressReport(IReadOnlyList<ProgressChart> Charts, IReadOnlyList<ProgressDay> Days,
    int Attempts, IReadOnlyList<DailyRating> RatingHistory, bool NeedsRatingImport, RankEstimate? Rc, RankEstimate? Ln)
{
    public RatingProfile? Profile => RatingHistory.LastOrDefault()?.Profile;
    public double? PlayerRating => Profile?.Overall;
    public int RatingCharts => Profile?.Charts ?? 0;
    internal FarmAccuracyHistory? FarmAccuracy
    {
        get; init;
    }

    internal static LocalProgressReport Build(IEnumerable<Play> archive, string player, int keys, TimeZoneInfo zone, string calculatorVersion)
    {
        var plays = archive.Where(p => p.Keys == keys && string.Equals(p.Replay?.Player, player, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.CapturedAt).ThenBy(p => p.Replay!.Id).ToArray();
        var charts = plays.GroupBy(HistoryChartKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProgressChart(group.First().Replay!.Title, group.ToArray(), Best(group))).ToArray();
        var days = plays.GroupBy(p => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.CapturedAt, zone).Date))
            .Select(group => new ProgressDay(group.Key, group.Count(), group.Count(p => p.Passed == true),
                Median(group.Where(p => p.Passed == true && p.Msd.HasValue).Select(p => p.Msd!.Value)),
                Best(group), group.Where(p => p.Passed == true).Max(AttemptOutcomes.AchievementAccuracy))).ToArray();
        var ratings = keys == 4 ? EtternaPlayerRating.BuildHistory(plays, calculatorVersion, zone) : [];
        var needsImport = plays.Any(p => p.NeedsVibroCheck || keys == 4 && p.Passed == true && p.Replay!.Calculator != calculatorVersion);
        var ratingFamilies = plays.GroupBy(ChartKey, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(charts, days, plays.Length, ratings, needsImport,
            PersonalDan(ratingFamilies, "rc-dan"), PersonalDan(ratingFamilies, "ln-dan"))
        {
            FarmAccuracy = plays.Length > 0 && LocalLibrary.OsuMania.Includes(plays[0].Replay?.Source)
                ? new FarmAccuracyHistory(plays) : null
        };
    }

    // Both clients archive the same online difficulty ID (or normalized local file digest)
    // with a client-specific prefix. Older archive entries may only have a chart hash.
    internal static string ChartKey(Play play) => play.Chart switch
    {
        { } chart when chart.StartsWith("stable-", StringComparison.Ordinal) => "osu-" + chart[7..],
        { } chart when chart.StartsWith("osu-", StringComparison.Ordinal) => chart,
        _ => play.Replay!.ChartHash
    };

    internal static string HistoryChartKey(Play play) =>
        AttemptVariant.RevisionKey(play.Replay?.ChartHash, play.Replay?.BeatmapMd5) is { } revision
            ? "revision-" + revision
            : "replay-" + play.Replay!.Id.ToString("N");

    private static double? Best(IEnumerable<Play> plays) => plays.Where(p => p.Passed == true).Max(p => p.Msd);

    private static double? Median(IEnumerable<double> source)
    {
        var sorted = source.Order().ToArray();
        return sorted.Length == 0 ? null : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static RankEstimate? PersonalDan(IEnumerable<IEnumerable<Play>> charts, string family)
    {
        var levels = charts.Select(chart => chart.Where(p => p.Passed == true).Select(p => p.VerifiedDan)
            .Where(dan => dan?.SystemId == family && dan.NumericValue.HasValue).MaxBy(dan => dan!.NumericValue))
            .OfType<RankEstimate>().OrderByDescending(rank => rank.NumericValue).Take(5).ToArray();
        return levels.Length == 0 ? null : levels[levels.Length / 2];
    }
}

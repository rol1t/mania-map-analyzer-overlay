using System.Globalization;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal enum HistorySort
{
    Recent, HighestMsd, MostPlayed
}

internal static class ChartHistory
{
    internal static ProgressChart[] Find(IEnumerable<ProgressChart> charts, string? query, HistorySort sort)
    {
        var matches = charts.Where(c => c.Title.Contains(query?.Trim() ?? "", StringComparison.OrdinalIgnoreCase));
        var ordered = sort switch
        {
            HistorySort.HighestMsd => matches.OrderByDescending(c => c.BestMsd).ThenByDescending(c => c.Attempts[0].CapturedAt),
            HistorySort.MostPlayed => matches.OrderByDescending(c => c.Attempts.Count).ThenByDescending(c => c.Attempts[0].CapturedAt),
            _ => matches.OrderByDescending(c => c.Attempts[0].CapturedAt)
        };
        return ordered.ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Attempts[0].Replay!.Id).ToArray();
    }

    internal static IEnumerable<Play> OrderAttempts(ProgressChart chart, HistorySort sort) =>
        sort == HistorySort.HighestMsd ? chart.Attempts.OrderByDescending(p => p.Msd).ThenByDescending(p => p.CapturedAt) : chart.Attempts;

    internal static int LastPage(int count, int size) => Math.Max(0, count - 1) / size;

    internal static bool RepeatedFailure(ProgressChart chart, Play play) => play.Passed == false &&
        AttemptVariant.For(play) is { } variant &&
        chart.Attempts.Where(p => p.CapturedAt <= play.CapturedAt && AttemptVariant.For(p) == variant)
            .Take(3).TakeWhile(p => p.Passed == false).Count() == 3;

    internal static double? AchievementAccuracy(Play play) => AttemptOutcomes.AchievementAccuracy(play);

    internal static string FormatDisplayAccuracy(Play play, CultureInfo culture)
    {
        // Lazer supplies its own score accuracy. Keep it primary and show the
        // stable-equivalent separately wherever it is available.
        if (AttemptConditions.ClientKey(play.Replay?.Source) != "lazer" && AchievementAccuracy(play) is { } accuracy)
        {
            return FormatAchievementAccuracy(accuracy, AttemptOutcomes.ClearAccuracy(play), culture);
        }
        return Math.Round(play.Accuracy * 100, 2, MidpointRounding.AwayFromZero).ToString("0.00", culture) + "%";
    }

    internal static string? FormatStableAccuracyNote(Play play, CultureInfo culture, double? stableAccuracy = null) =>
        AttemptConditions.ClientKey(play.Replay?.Source) == "lazer" && (AttemptOutcomes.StableAccuracy(play) ?? stableAccuracy) is { } accuracy
            ? UiText.Format("history.stable_acc", FormatAchievementAccuracy(accuracy, AttemptOutcomes.OsuClear, culture))
            : null;

    internal static string FormatAchievementAccuracy(double accuracy, double target, CultureInfo culture) =>
        Math.Round(AccuracyForDisplay(accuracy, target) * 100, 2, MidpointRounding.AwayFromZero).ToString("0.00", culture) + "%";

    internal static double AccuracyForDisplay(double accuracy, double target)
    {
        var roundedPercent = Math.Round(accuracy * 100, 2, MidpointRounding.AwayFromZero);
        var almost = target == AttemptOutcomes.OsuClear ? .95 : .92;
        if (accuracy < target && roundedPercent >= target * 100)
        {
            return target - .0001;
        }
        if (accuracy < almost && roundedPercent >= almost * 100)
        {
            return almost - .0001;
        }
        return accuracy;
    }

    internal static string Achievement(Play play) => AttemptOutcomes.Achievement(play).ToString().ToLowerInvariant();
}

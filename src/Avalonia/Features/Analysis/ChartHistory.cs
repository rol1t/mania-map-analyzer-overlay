using System.Globalization;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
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
        chart.Attempts.Where(p => p.CapturedAt <= play.CapturedAt && p.Replay?.Source == play.Replay?.Source &&
                p.Replay?.Mods == play.Replay?.Mods && Math.Abs(p.Rate - play.Rate) < .00001)
            .Take(3).TakeWhile(p => p.Passed == false).Count() == 3;

    internal static double? AchievementAccuracy(Play play)
    {
        var native = play.Replay?.Source == "etterna";
        return native ? play.Accuracy : play.StableAccuracy ??
            (play.Replay?.Source == "stable" && !play.Replay.Mods.Split(',').Contains("V2") ? play.Accuracy : (double?)null);
    }

    internal static string FormatDisplayAccuracy(Play play, CultureInfo culture)
    {
        // Lazer supplies its own score accuracy. Keep it primary and show the
        // stable-equivalent separately wherever it is available.
        var accuracy = play.Replay?.Source == "lazer" ? play.Accuracy : AchievementAccuracy(play) ?? play.Accuracy;
        var target = play.Replay?.Source == "etterna" ? .93 : .96;
        return FormatPercent(accuracy, target, play.Passed == true && play.Replay?.Source != "lazer", culture);
    }

    internal static string? FormatStableAccuracyNote(Play play, CultureInfo culture, double? stableAccuracy = null) =>
        play.Replay?.Source == "lazer" && (stableAccuracy ?? play.StableAccuracy) is { } accuracy
            ? UiText.Format("history.stable_acc", FormatPercent(accuracy, .96, play.Passed == true, culture))
            : null;

    private static string FormatPercent(double accuracy, double target, bool preventFalseClear, CultureInfo culture)
    {
        var roundedPercent = Math.Round(accuracy * 100, 2, MidpointRounding.AwayFromZero);
        if (preventFalseClear && accuracy < target && roundedPercent >= target * 100)
        {
            roundedPercent = target * 100 - .01;
        }
        return roundedPercent.ToString("0.00", culture) + "%";
    }

    internal static string Achievement(Play play)
    {
        if (play.Passed != true)
        {
            return "failed";
        }
        var accuracy = AchievementAccuracy(play);
        var target = play.Replay?.Source == "etterna" ? .93 : .96;
        return accuracy >= target ? "cleared" : accuracy >= target - .01 ? "almost" : "passed";
    }
}

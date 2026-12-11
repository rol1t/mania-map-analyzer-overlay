using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal enum AttemptAchievement
{
    Unknown, Failed, Passed, Almost, Cleared
}

internal enum AttemptGoal
{
    None, Pass, Clear
}

internal static class AttemptOutcomes
{
    internal const double OsuClear = 0.96;
    internal const double EtternaClear = 0.93;

    internal static double ClearAccuracy(Play play) =>
        AttemptConditions.ClientKey(play.Replay?.Source) == "etterna" ? EtternaClear : OsuClear;

    internal static double? StableAccuracy(Play play)
    {
        var replay = play.Replay;
        var source = AttemptConditions.ClientKey(replay?.Source);
        if (source is not ("stable" or "lazer"))
        {
            return null;
        }

        if (ValidAccuracy(play.StableAccuracy) is { } equivalent)
        {
            return equivalent;
        }
        if (play.Judgements is { Perfect: >= 0, Great: >= 0, Good: >= 0, Ok: >= 0, Meh: >= 0, Miss: >= 0 } counts &&
            PlayMsdHistory.StableAccuracy(counts) is { } restored)
        {
            return restored;
        }

        // Stable's native score percent already uses the classic weights except in ScoreV2.
        return source == "stable" && replay is { ModsKnown: true, Mods: { } mods } &&
            !mods.Split([',', '+', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains("V2", StringComparer.OrdinalIgnoreCase)
            ? ValidAccuracy(play.Accuracy)
            : null;
    }

    internal static double? AchievementAccuracy(Play play) =>
        AttemptConditions.ClientKey(play.Replay?.Source) == "etterna" ? ValidAccuracy(play.Accuracy) : StableAccuracy(play);

    internal static AttemptAchievement Achievement(Play play) => play.Passed switch
    {
        false => AttemptAchievement.Failed,
        true => PassedAchievement(AchievementAccuracy(play), ClearAccuracy(play)),
        _ => AttemptAchievement.Unknown
    };

    internal static AttemptAchievement PassedAchievement(double? accuracy, double target) =>
        accuracy >= target ? AttemptAchievement.Cleared
        : accuracy >= (target == OsuClear ? .95 : .92) ? AttemptAchievement.Almost : AttemptAchievement.Passed;

    internal static bool AtNormalRate(Play play) => AttemptConditions.For(play) is { RateTicks: AttemptConditions.NormalRate } conditions &&
        (conditions.Client == "etterna" || conditions.Mods.Length == 0 && conditions.SettingsKey is null);

    internal static bool ClearedAtNormalRate(Play play) =>
        AtNormalRate(play) && Achievement(play) == AttemptAchievement.Cleared;

    private static double? ValidAccuracy(double? accuracy) =>
        accuracy is >= 0 and <= 1 && double.IsFinite(accuracy.Value) ? accuracy : null;
}

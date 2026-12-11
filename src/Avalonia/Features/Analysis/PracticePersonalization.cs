using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class PracticePersonalization
{
    internal const string PracticeSource = "minacalc-527";
    internal const string DisplayedSource = "displayed-chart";

    internal static bool IsOverall(SkillMetric skill) => string.Equals(skill.Label, "Overall", StringComparison.OrdinalIgnoreCase) ||
        skill.Id is "skills.overall" or "overall";

    internal static MapPracticeSnapshot? Describe(AttemptSummary? attempts, PracticeEstimate? workload, PracticeChartData? data,
        RatingProfile? profile, IReadOnlyList<SkillMetric>? displayedSkills = null, PracticeForecastSnapshot? forecast = null)
    {
        var practicePeak = data is { Vibro: null } ? PracticeAdvisor.MainSkill(data) : null;
        var displayPeak = displayedSkills?.Where(skill => !IsOverall(skill) &&
            skill.Value is double value && value > 0 && double.IsFinite(value)).MaxBy(skill => skill.Value)?.Label;
        if (attempts is null && workload is null && practicePeak is null && displayPeak is null)
        {
            return null;
        }
        return WithAttempts(new()
        {
            PeakSkill = practicePeak ?? displayPeak,
            PeakSource = practicePeak is not null ? PracticeSource : displayPeak is not null ? DisplayedSource : null,
            WorkloadSource = workload is null ? null : PracticeSource,
            HasSkillEstimate = workload is not null,
            ProfileCharts = profile?.Charts ?? 0,
            Forecast = forecast
        }, attempts);
    }

    internal static MapPracticeSnapshot WithAttempts(MapPracticeSnapshot source, AttemptSummary? attempts) => source with
    {
        Achievement = attempts?.Achievement switch
        {
            AttemptAchievement.Passed => "passed",
            AttemptAchievement.Almost => "almost",
            AttemptAchievement.Cleared => "cleared",
            _ => null
        },
        Goal = attempts is { ConditionsKnown: true } known ? known.Goal switch
        {
            AttemptGoal.Pass => "pass",
            AttemptGoal.Clear => "clear",
            _ => null
        } : null,
        BestAccuracy = attempts?.BestRelevantAccuracy,
        BestDisplayAccuracy = attempts is { BestAccuracy: { } best, BestRelevantAccuracy: { } accuracy }
            ? ChartHistory.AccuracyForDisplay(accuracy, AttemptOutcomes.ClearAccuracy(best)) : null,
        BestMsd = attempts?.BestMsd?.Msd,
        PointsToClear = attempts?.PointsToClear,
        VariantAttempts = attempts?.AttemptCount ?? 0
    };

    internal static PracticeForecastSnapshot? Predict(PracticeCalibration? model, AttemptVariant? variant,
        string song, PracticeEstimate? estimate, PracticeChartData? data, double? lengthMs, RatingProfile? profile)
    {
        if (model is null || estimate is null || data is null ||
            PracticeCalibrationArchive.Features(variant, song, estimate, data, lengthMs, profile) is not { } features ||
            model.Predict(features) is not { } prediction)
        {
            return null;
        }
        return new(prediction.Pass, prediction.Clear, prediction.StableAccuracy, prediction.Evidence.Attempts, prediction.Evidence.Charts);
    }
}

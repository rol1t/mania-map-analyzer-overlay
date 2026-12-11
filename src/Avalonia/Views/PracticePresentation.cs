using System.Globalization;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal static class PracticePresentation
{
    internal static string? Goal(MapPracticeSnapshot? practice, CultureInfo culture) => practice?.Goal switch
    {
        "pass" => UiText.Get("practice.goal_pass"),
        "clear" when practice.PointsToClear is { } points => UiText.Format("practice.goal_points",
            points < .005 ? "<" + .01.ToString("0.00", culture) : points.ToString("0.00", culture)),
        "clear" => UiText.Get("practice.goal_clear"),
        _ => null
    };

    internal static string? Forecast(MapPracticeSnapshot? practice, CultureInfo culture) => practice?.Forecast is { } forecast
        ? UiText.Format("practice.probabilities", forecast.Pass.ToString("P0", culture), forecast.Clear.ToString("P0", culture),
            forecast.AccuracyOnPass.ToString("P2", culture), forecast.Attempts, forecast.Charts)
        : null;

    internal static string WorkloadHint(string tier, PracticeEstimate? estimate, MapPracticeSnapshot? practice, CultureInfo culture)
    {
        var parts = new List<string> { UiText.Get(tier == "insufficient" ? "practice.insufficient_hint" : "chip." + tier) };
        if (estimate is not null)
        {
            parts.Add(UiText.Format("practice.workload_margin", estimate.Margin.ToString("+0.00;-0.00;0.00", culture), estimate.Skill));
        }
        if (practice?.PeakSkill is { } peak)
        {
            parts.Add(UiText.Format("practice.peak_provenance", peak, UiText.Get(
                practice.PeakSource == PracticePersonalization.PracticeSource ? "practice.mina527" : "practice.displayed_source")));
        }
        if (practice is { } facts)
        {
            parts.Add(UiText.Format("practice.history_count", facts.VariantAttempts, facts.ProfileCharts));
        }
        if (Forecast(practice, culture) is { } forecast)
        {
            parts.Add(forecast);
        }
        return string.Join(Environment.NewLine, parts);
    }
}

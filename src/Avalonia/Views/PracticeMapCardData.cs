using System.Globalization;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal sealed record MapDetail(string Label, string Value);

internal sealed record PracticeMapCardData(string Hash, double Rate, string Title, string Song, string? Difficulty,
    IReadOnlyList<MapChip> Chips, string Metrics, string? Pp, string? Accuracy, string Context,
    IReadOnlyList<MapDetail> Details, string DetailsLabel, int OnlineId, string? Artwork, string OpenLabel, double CoverSize)
{
    public bool CanOpen => OnlineId > 0;

    internal static PracticeMapCardData From(PracticeSuggestion suggestion, CultureInfo culture, double coverSize = 72)
    {
        var chart = suggestion.Entry.Chart;
        var variant = suggestion.Variant;
        var data = variant?.Data ?? suggestion.Entry.Data;
        var rate = variant?.Rate ?? 1;
        var chips = new List<MapChip>();
        var details = new List<MapDetail>();
        chips.Add(MapChip.Keys(chart.Keys));
        chips.Add(MapChip.Mod(PlaybackModifiers.Label(rate, null)));
        if (variant is not null)
        {
            details.Add(new("SR/MSD", Number(variant.Stars / data.Msd)));
            if (variant.Rc is { Length: > 0 } rc)
            {
                details.Add(new("RC DAN", rc));
            }
            if (variant.Ln is { Length: > 0 } ln)
            {
                details.Add(new("LN DAN", ln));
            }
        }
        chips.AddRange(MapChip.Personal(suggestion.Estimate, suggestion.PersonalPractice, chart.Keys == 4 && variant is null, suggestion.Tier));
        if (suggestion.Dan is { } dan)
        {
            chips.Add(new(dan.Chart, "#514352", "chip.farm_dan", dan.Player));
        }
        if (suggestion.Estimate is { } estimate)
        {
            details.Add(new(UiText.Get("practice.limiting_skill"), estimate.Skill));
            details.Add(new(UiText.Get("practice.skill_margin"), Number(estimate.Margin)));
        }
        if (PracticePresentation.Goal(suggestion.PersonalPractice, culture) is { } goal)
        {
            details.Add(new(UiText.Get("practice.goal_label"), goal));
        }
        if (suggestion.PersonalPractice is { BestMsd: { } bestMsd })
        {
            details.Add(new(UiText.Get("practice.best_msd"), Number(bestMsd)));
        }
        if (suggestion.PersonalPractice is { BestAccuracy: { } bestAccuracy })
        {
            var record = ChartHistory.FormatAchievementAccuracy(bestAccuracy, AttemptOutcomes.OsuClear, culture);
            details.Add(new(UiText.Get("progress.best_accuracy"), record));
        }
        if (PracticePresentation.Forecast(suggestion.PersonalPractice, culture) is { } forecast)
        {
            details.Add(new(UiText.Get("practice.local_forecast"), forecast));
        }
        chips.AddRange(ChartSkillChips.For(suggestion).Visible);
        if (data.ScrollVelocity?.Level is { } sv)
        {
            var label = UiText.Get("practice.sv_" + sv);
            details.Add(new("SV", label));
            if (sv is "hard" or "memory-like")
            {
                chips.Add(new(label, "#55475D", "chip.sv_" + sv));
            }
        }
        var duration = chart.LengthMs > 0 ? TimeSpan.FromMilliseconds(chart.LengthMs / rate) : (TimeSpan?)null;
        var context = duration?.ToString(duration.Value.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", culture) ?? "";
        var stars = variant?.Stars ?? chart.Stars;
        var metrics = string.Join("   ·   ", new[] { stars is double sr ? $"{Number(sr)} SR" : null,
            data.Msd is double msd ? $"{Number(msd)} MSD" : null }.OfType<string>());
        return new(chart.Hash, rate, chart.Title, chart.Song, chart.Difficulty, chips, metrics,
            suggestion.Pp is double pp ? $"≈ {PracticeAdvisor.DisplayPp(pp).ToString("N0", culture)} pp" : null,
            suggestion.PpAccuracy is { } accuracy ? UiText.Format(suggestion.StretchScore ? "practice.pp_stretch_at_accuracy" : "practice.pp_at_accuracy",
                accuracy.ToString("0.##", culture)) : null,
            context, details, UiText.Get("practice.card_details"), chart.OnlineId,
            HomeCatalog.Artwork(suggestion.Entry), chart.OnlineId > 0 ? UiText.Format("practice.open_map", chart.Title) : chart.Title, coverSize);

        string Number(double? number) => number?.ToString("0.00", culture) ?? "—";
    }
}

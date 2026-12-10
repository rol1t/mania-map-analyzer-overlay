using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal sealed record RatingSeries(int? Skill, IBrush Color)
{
    internal static IReadOnlyList<RatingSeries> All
    {
        get;
    } =
    [
        new(null, Brush.Parse("#F8F5F7")),
        new(0, Brush.Parse("#A2CECA")), new(1, Brush.Parse("#DFABCA")), new(2, Brush.Parse("#D6B590")),
        new(3, Brush.Parse("#B9ACE4")), new(4, Brush.Parse("#D99796")), new(5, Brush.Parse("#ADBF96")),
        new(6, Brush.Parse("#99B9DB"))
    ];

    internal string Label => Skill is int axis ? EtternaPlayerRating.SkillNames[axis] : UiText.Get("progress.overall");
    internal double Value(RatingProfile profile) => Skill is int axis ? profile.Skills[axis] : profile.Overall;
}

public sealed class RatingHistoryChart : Control
{
    private IReadOnlyList<DailyRating> _days = [];
    private IReadOnlyList<RatingSeries> _series = [];
    private CultureInfo _culture = CultureInfo.InvariantCulture;

    internal void SetSeries(IReadOnlyList<DailyRating> days, IReadOnlyList<RatingSeries> series, CultureInfo culture)
    {
        _days = days;
        _series = series;
        _culture = culture;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_days.Count == 0 || _series.Count == 0 || Bounds.Width < 100 || Bounds.Height < 60)
        {
            return;
        }

        const double left = 42, top = 10;
        var right = Bounds.Width - 10;
        var bottom = Bounds.Height - 25;
        var low = Math.Floor(_days.Min(d => _series.Min(s => s.Value(d.Profile))));
        var high = Math.Max(low + 1, Math.Ceiling(_days.Max(d => _series.Max(s => s.Value(d.Profile)))));
        var first = _days[0].Date;
        var last = _days[^1].Date;
        double X(DateOnly d) => first == last ? (left + right) / 2 : left + (right - left) * (d.DayNumber - first.DayNumber) / Math.Max(1, last.DayNumber - first.DayNumber);
        double Y(double n) => bottom - (bottom - top) * (n - low) / (high - low);
        FormattedText Label(string text) => new(text, _culture, FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.LightGray);
        var grid = new Pen(Brushes.DimGray, 0.6);
        for (var i = 0; i <= 2; i++)
        {
            var value = low + i * (high - low) / 2;
            context.DrawLine(grid, new(left, Y(value)), new(right, Y(value)));
            context.DrawText(Label(value.ToString("0.#", _culture)), new(2, Y(value) - 7));
        }
        context.DrawText(Label(first.ToString("d", _culture)), new(left, bottom + 5));
        if (first != last)
        {
            var label = Label(last.ToString("d", _culture));
            context.DrawText(label, new(right - label.Width, bottom + 5));
        }
        foreach (var series in _series.Reverse())
        {
            var pen = series.Skill.HasValue ? new Pen(series.Color, 1.8) : new Pen(series.Color, 2.4, DashStyle.Dash);
            var prev = new Point(X(first), Y(series.Value(_days[0].Profile)));
            foreach (var day in _days.Skip(1))
            {
                var next = new Point(X(day.Date), Y(series.Value(day.Profile)));
                var corner = new Point(next.X, prev.Y);
                context.DrawLine(pen, prev, corner);
                context.DrawLine(pen, corner, next);
                prev = next;
            }
            context.DrawEllipse(series.Color, null, prev, 3, 3);
        }
    }
}

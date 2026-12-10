using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed class CoverDifficultyChart : Control
{
    private const double MaximumIsolatedDipSpanMs = 1800;
    private static readonly Pen _rcLine = new(Brush.Parse("#DAF87981"), 1.75);
    private static readonly Pen _lnLine = new(Brush.Parse("#DA73B4FF"), 1.75);
    private static readonly IBrush _rcArea = Brush.Parse("#34F87981");
    private static readonly IBrush _lnArea = Brush.Parse("#3473B4FF");
    private DifficultyTimelineSnapshot? _sourceRc;
    private DifficultyTimelineSnapshot? _sourceLn;
    private DifficultyTimelinePoint[] _rc = [];
    private DifficultyTimelinePoint[] _ln = [];
    private double _duration;
    private double _peak;

    internal bool HasRc => _rc.Length > 0;
    internal bool HasLn => _ln.Length > 0;

    internal void SetTimelines(DifficultyTimelineSnapshot? rc, DifficultyTimelineSnapshot? ln)
    {
        if (ReferenceEquals(rc, _sourceRc) && ReferenceEquals(ln, _sourceLn))
        {
            return;
        }

        _sourceRc = rc;
        _sourceLn = ln;
        _rc = PrepareDisplayPoints(rc);
        _ln = PrepareDisplayPoints(ln);
        _peak = Math.Max(_rc.Select(point => point.Value).DefaultIfEmpty().Max(), _ln.Select(point => point.Value).DefaultIfEmpty().Max());
        _duration = Math.Max(Duration(rc, _rc), Duration(ln, _ln));
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_peak <= 0 || Bounds.Width < 30 || Bounds.Height < 12)
        {
            return;
        }

        DrawSeries(context, _rc, _rcLine, _rcArea);
        DrawSeries(context, _ln, _lnLine, _lnArea);
    }

    private void DrawSeries(DrawingContext context, DifficultyTimelinePoint[] series, Pen line, IBrush area)
    {
        if (series.Length == 0)
        {
            return;
        }

        var bottom = Bounds.Height - 1;
        Point Project(DifficultyTimelinePoint point) => new(
            1 + point.TimeMs / Math.Max(1, _duration) * (Bounds.Width - 2),
            bottom - point.Value / _peak * (bottom - 3));
        var first = Project(series[0]);
        if (series.Length == 1)
        {
            context.DrawEllipse(line.Brush, null, first, 2, 2);
            return;
        }

        var fill = new StreamGeometry();
        var stroke = new StreamGeometry();
        using (var drawing = fill.Open())
        using (var trace = stroke.Open())
        {
            drawing.BeginFigure(new Point(first.X, bottom), true);
            drawing.LineTo(first);
            trace.BeginFigure(first, false);
            var previous = first;
            for (var index = 1; index < series.Length; index++)
            {
                var next = Project(series[index]);
                // Horizontal handles make the segments meet smoothly without going
                // above a local peak or dipping below either sample.
                var offset = (next.X - previous.X) / 3;
                var start = new Point(previous.X + offset, previous.Y);
                var end = new Point(next.X - offset, next.Y);
                drawing.CubicBezierTo(start, end, next);
                trace.CubicBezierTo(start, end, next);
                previous = next;
            }
            drawing.LineTo(new Point(previous.X, bottom));
            drawing.EndFigure(true);
            trace.EndFigure(false);
        }

        context.DrawGeometry(area, null, fill);
        context.DrawGeometry(null, line, stroke);
    }

    internal static DifficultyTimelinePoint[] PrepareDisplayPoints(DifficultyTimelineSnapshot? timeline)
    {
        var points = timeline?.Points.Where(point => point.TimeMs >= 0 && double.IsFinite(point.TimeMs) &&
            point.Value >= 0 && double.IsFinite(point.Value)).GroupBy(point => point.TimeMs)
            .Select(group => group.MaxBy(point => point.Value)!).OrderBy(point => point.TimeMs).ToArray() ?? [];
        if (!points.Any(point => point.Value > 0))
        {
            return [];
        }

        var display = points.ToArray();
        for (var index = 1; index < points.Length - 1; index++)
        {
            var before = points[index - 1];
            var point = points[index];
            var after = points[index + 1];
            var span = after.TimeMs - before.TimeMs;
            if (span <= MaximumIsolatedDipSpanMs && point.Value < Math.Min(before.Value, after.Value) * 0.65)
            {
                var fraction = (point.TimeMs - before.TimeMs) / span;
                display[index] = point with
                {
                    Value = before.Value + (after.Value - before.Value) * fraction
                };
            }
        }

        return display;
    }

    private static double Duration(DifficultyTimelineSnapshot? snapshot, DifficultyTimelinePoint[] points) =>
        Math.Max(points.Length == 0 ? 0 : points[^1].TimeMs,
            snapshot?.DurationMs is { } duration && double.IsFinite(duration) ? duration : 0);
}

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed class ReplayOffsetChart : Control
{
    private static readonly double[] _thresholds = [22.5, 45, 90, 135];
    private static readonly IBrush[] _colors = [Brush.Parse("#D7E6FA"), Brush.Parse("#F1CF7B"), Brush.Parse("#8BC8AD"),
        Brush.Parse("#91AECF"), Brush.Parse("#BA93C1")];
    private static readonly IBrush _missColor = Brush.Parse("#E690A2");
    private ReplayBreakdown? _data;
    private Rect _plot;
    private double _range;
    private int _selected = -1;
    internal event Action<ReplayNote?>? SelectionChanged;

    internal void Clear()
    {
        _data = null;
        Select(-1);
        InvalidateVisual();
    }

    internal void SetData(ReplayBreakdown data)
    {
        _data = data;
        _range = Math.Max(180, Math.Ceiling(data.Notes.Max(n => Math.Abs(n.OffsetMs ?? 0)) / 45) * 45);
        Select(-1);
        InvalidateVisual();
    }

    private Point Location(ReplayNote note)
    {
        var x = _plot.X + _plot.Width * note.Position / Math.Max(.001, _data!.End);
        var y = note.OffsetMs is double offset ? _plot.Center.Y - offset / _range * _plot.Height / 2 : _plot.Y - 12;
        return new(x, y);
    }

    private void Select(int index)
    {
        if (_selected == index)
        {
            return;
        }
        _selected = index;
        SelectionChanged?.Invoke(index < 0 ? null : _data!.Notes[index]);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_data is not { Notes.Count: > 0 } data || _plot.Width <= 0)
        {
            return;
        }
        var pointer = e.GetPosition(this);
        // Notes are already sorted. Limit the search to the pointer's horizontal neighborhood.
        const double tolerance = 13;
        var from = (pointer.X - tolerance - _plot.X) * data.End / _plot.Width;
        var lo = 0;
        var hi = data.Notes.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (data.Notes[mid].Position < from)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        var best = -1;
        var distance = tolerance * tolerance;
        for (var i = lo; i < data.Notes.Count; i++)
        {
            var p = Location(data.Notes[i]);
            var dx = p.X - pointer.X;
            if (dx > tolerance)
            {
                break;
            }
            var dy = p.Y - pointer.Y;
            var squared = dx * dx + dy * dy;
            if (squared < distance)
            {
                best = i;
                distance = squared;
            }
        }
        Select(best);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Select(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_data is { Notes.Count: > 0 } data && e.Key is Key.Left or Key.Right)
        {
            Select(Math.Clamp(_selected + (e.Key == Key.Left ? -1 : 1), 0, data.Notes.Count - 1));
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (_data is not { } data || Bounds.Width < 150 || Bounds.Height < 85)
        {
            return;
        }
        var culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
        var muted = this.TryFindResource("GraphiteMuted", out var resource) && resource is IBrush brush ? brush : Brushes.LightGray;
        FormattedText Label(string value) => new(value, culture, FlowDirection.LeftToRight, Typeface.Default, 12, muted);
        var late = Label(UiText.Format("history.plot_late", _range));
        var early = Label(UiText.Format("history.plot_early", _range));
        var miss = Label(UiText.Get("history.miss"));
        var margin = Math.Max(miss.Width, Math.Max(late.Width, early.Width)) + 10;
        _plot = new(margin, 24, Math.Max(1, Bounds.Width - margin - 8), Bounds.Height - 48);
        context.DrawRectangle(Brush.Parse("#32242B"), null, new Rect(_plot.X, _plot.Y - 20, _plot.Width, 15));
        context.DrawText(miss, new Point(0, _plot.Y - 20));
        context.DrawText(late, new Point(0, _plot.Y - 4));
        context.DrawText(early, new Point(0, _plot.Bottom - 13));
        context.DrawText(Label("0"), new Point(0, _plot.Center.Y - 8));
        for (var i = 0; i < _thresholds.Length; i++)
        {
            var dy = _thresholds[i] / _range * _plot.Height / 2;
            using (context.PushOpacity(.38))
            {
                var pen = new Pen(_colors[i], 1);
                foreach (var y in new[] { _plot.Center.Y - dy, _plot.Center.Y + dy })
                {
                    context.DrawLine(pen, new(_plot.X, y), new(_plot.Right, y));
                }
            }
        }
        context.DrawLine(new Pen(muted, 1), new(_plot.X, _plot.Center.Y), new(_plot.Right, _plot.Center.Y));
        foreach (var note in data.Notes)
        {
            var point = Location(note);
            if (note.OffsetMs is not double offset)
            {
                context.DrawRectangle(_missColor, null, new Rect(point.X - 1, point.Y - 3.5, 2, 7));
                continue;
            }
            var band = Array.BinarySearch(_thresholds, Math.Abs(offset));
            context.DrawEllipse(_colors[band < 0 ? ~band : band], null, point, 1.5, 1.5);
        }
        if (_selected >= 0)
        {
            context.DrawEllipse(null, new Pen(Brushes.White, 1.5), Location(data.Notes[_selected]), 4.5, 4.5);
        }
        for (var i = 0; i <= 2; i++)
        {
            var label = Label(ReplayDetailWindow.FormatPosition(data.End * i / 2, data.Beats));
            context.DrawText(label, new(_plot.X + i * (_plot.Width - label.Width) / 2, _plot.Bottom + 5));
        }
    }
}

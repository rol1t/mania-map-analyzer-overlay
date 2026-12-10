using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal enum DailyMetric
{
    Msd, Attempts, Accuracy
}

public sealed class DailyProgressChart : Control
{
    private static readonly Pen _primary = new(Brush.Parse("#E3ACC6"), 2.8);
    private static readonly Pen _secondary = new(Brush.Parse("#A2C6B5"), 1.8, DashStyle.Dash);
    private static readonly Pen _gridLine = new(Brush.Parse("#504850"), 1);
    private ProgressDay[] _days = [];
    private int[] _dates = [];
    private int _index = -1;
    private DailyMetric _metric;
    private CultureInfo _culture = CultureInfo.InvariantCulture;
    private Rect _plot;

    internal event Action? SelectionChanged;
    internal ProgressDay? SelectedDay => _index < 0 ? null : _days[_index];
    internal bool HasPreviousDay => _index > 0;
    internal bool HasNextDay => _index + 1 < _days.Length;

    internal void SetSeries(IReadOnlyList<ProgressDay> days, DailyMetric metric, CultureInfo culture)
    {
        var selected = HasNextDay ? SelectedDay?.Date : null;
        _days = days.Reverse().ToArray();
        _dates = _days.Select(d => d.Date.DayNumber).ToArray();
        _metric = metric;
        _culture = culture;
        _index = selected.HasValue ? Array.BinarySearch(_dates, selected.Value.DayNumber) : -1;
        if (_index < 0)
        {
            _index = _days.Length - 1;
        }
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    internal void MoveSelection(int delta)
    {
        if (_days.Length > 0)
        {
            SelectIndex(Math.Clamp(_index + delta, 0, _days.Length - 1));
        }
    }

    private void SelectIndex(int index)
    {
        if (index != _index)
        {
            _index = index;
            SelectionChanged?.Invoke();
            InvalidateVisual();
        }
    }

    private void SelectAt(Point position)
    {
        if (_dates.Length < 2 || !_plot.Contains(position))
        {
            return;
        }

        var target = _dates[0] + (position.X - _plot.X) / _plot.Width * (_dates[^1] - _dates[0]);
        var index = Array.BinarySearch(_dates, (int)Math.Ceiling(target));
        var right = index >= 0 ? index : Math.Min(~index, _dates.Length - 1);
        SelectIndex(right > 0 && target - _dates[right - 1] < _dates[right] - target ? right - 1 : right);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SelectAt(e.GetPosition(this));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        SelectAt(e.GetPosition(this));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Left or Key.Right)
        {
            MoveSelection(e.Key == Key.Right ? 1 : -1);
            e.Handled = true;
        }
    }

    private (double? First, double? Second) Values(ProgressDay day) => _metric switch
    {
        DailyMetric.Attempts => (day.Attempts, day.Passed),
        DailyMetric.Accuracy => (100 * day.BestAccuracy, null),
        _ => (day.MedianMsd, day.BestMsd)
    };

    private FormattedText Label(string text) => new(text, _culture, FlowDirection.LeftToRight,
        Typeface.Default, 11, Brushes.LightGray);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (_days.Length == 0 || Bounds.Width < 140 || Bounds.Height < 70)
        {
            return;
        }

        var low = double.PositiveInfinity;
        var high = double.NegativeInfinity;
        foreach (var day in _days)
        {
            var (first, second) = Values(day);
            low = Math.Min(low, Math.Min(first ?? double.PositiveInfinity, second ?? double.PositiveInfinity));
            high = Math.Max(high, Math.Max(first ?? double.NegativeInfinity, second ?? double.NegativeInfinity));
        }

        var hasValues = double.IsFinite(low);
        low = hasValues && _metric is DailyMetric.Msd or DailyMetric.Accuracy ? Math.Floor(low) : 0;
        high = Math.Max(low + 1, Math.Ceiling(high));
        if (_metric == DailyMetric.Accuracy && high > 100)
        {
            high = 100;
            low = Math.Min(low, 99);
        }
        string Tick(double n) => n.ToString(_metric == DailyMetric.Attempts ? "N0" : "0.##", _culture);
        var left = Math.Max(Label(Tick(low)).Width, Label(Tick(high)).Width) + 12;
        _plot = new(left, 12, Math.Max(1, Bounds.Width - left - 10), Bounds.Height - 42);
        double X(int date) => _dates[0] == _dates[^1] ? _plot.Center.X :
            _plot.X + _plot.Width * (date - _dates[0]) / (_dates[^1] - _dates[0]);
        double Y(double value) => _plot.Bottom - _plot.Height * (value - low) / (high - low);
        if (hasValues)
        {
            var ticks = _metric == DailyMetric.Attempts ? (int)Math.Min(4, high - low) : 4;
            for (var i = 0; i <= ticks; i++)
            {
                var value = low + i * (high - low) / ticks;
                if (_metric == DailyMetric.Attempts)
                {
                    value = Math.Round(value);
                }
                var y = Y(value);
                var label = Label(Tick(value));
                context.DrawLine(_gridLine, new(_plot.X, y), new(_plot.Right, y));
                context.DrawText(label, new(_plot.X - label.Width - 6, y - label.Height / 2));
            }
        }
        else
        {
            var empty = Label(UiText.Get("progress.no_daily_msd"));
            context.DrawText(empty, new(Math.Max(0, _plot.Center.X - empty.Width / 2), _plot.Center.Y));
        }

        var span = _dates[^1] - _dates[0];
        var intervals = Math.Min(span, Math.Clamp((int)(_plot.Width / 120), 1, 5));
        for (var i = 0; i <= intervals; i++)
        {
            var date = _dates[0] + (int)Math.Round(i * (double)span / Math.Max(1, intervals));
            var label = Label(DateOnly.FromDayNumber(date).ToString("d", _culture));
            context.DrawText(label, new(Math.Clamp(X(date) - label.Width / 2, 0, Bounds.Width - label.Width), _plot.Bottom + 7));
        }

        var cursor = X(_dates[_index]);
        context.DrawLine(new Pen(Brushes.Gray, 1), new(cursor, _plot.Y), new(cursor, _plot.Bottom));
        void DrawSeries(Pen pen, bool secondary)
        {
            Point? previous = null;
            for (var i = 0; i < _days.Length; i++)
            {
                var (first, second) = Values(_days[i]);
                if ((secondary ? second : first) is not double value)
                {
                    previous = null;
                    continue;
                }
                var point = new Point(X(_dates[i]), Y(value));
                if (previous is { } from && _dates[i] == _dates[i - 1] + 1)
                {
                    context.DrawLine(pen, from, point);
                }
                var radius = i == _index ? (secondary ? 3 : 4.5) : pen.Thickness / 2;
                context.DrawEllipse(pen.Brush, null, point, radius, radius);
                previous = point;
            }
        }
        DrawSeries(_primary, false);
        if (_metric is DailyMetric.Msd or DailyMetric.Attempts)
        {
            DrawSeries(_secondary, true);
        }
    }
}

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal readonly record struct MapSkillRadarDisplay(bool ShowTimeline, bool ShowInlineRadar, bool ShowSkillsButton,
    bool EnableChartToggle)
{
    internal static bool FitsInline(Size size) => size.Width >= 680 && size.Height >= 260;

    internal static double InlineColumnWidth(double bannerWidth) => Math.Clamp(bannerWidth * 0.35, 336, 396);

    internal static MapSkillRadarDisplay For(Size size, bool cardVisible, bool nativeWidget, bool hasMap,
        bool showChart, bool hasTimeline, bool hasRadar)
    {
        var eligible = cardVisible && nativeWidget && hasMap;
        var fits = FitsInline(size);
        var showTimeline = eligible && showChart && hasTimeline;
        var showInlineRadar = eligible && showChart && fits && hasRadar;
        return new(showTimeline, showInlineRadar, eligible && hasRadar,
            eligible && (hasTimeline || fits && hasRadar));
    }
}

internal sealed record MapSkillRadarAxis(string Label, double Value, string DisplayValue, Point Position,
    FormattedText LabelText, FormattedText ValueText, Point LabelOrigin, Point ValueOrigin, IBrush MarkerBrush);

internal sealed class MapSkillRadarLayout
{
    internal static MapSkillRadarLayout Empty { get; } = new(default, 0, [], [], [], new(), [], false, default);

    internal Point Center
    {
        get;
    }
    internal double Radius
    {
        get;
    }
    internal StreamGeometry[] RingGeometry
    {
        get;
    }
    internal Point[] OuterAxes
    {
        get;
    }
    internal Point[] DataPoints
    {
        get;
    }
    internal StreamGeometry DataGeometry
    {
        get;
    }
    internal IReadOnlyList<MapSkillRadarAxis> Axes
    {
        get;
    }
    internal bool ShowOverallPill
    {
        get;
    }
    internal Rect OverallPill
    {
        get;
    }

    internal MapSkillRadarLayout(Point center, double radius, StreamGeometry[] ringGeometry, Point[] outerAxes,
        Point[] dataPoints, StreamGeometry dataGeometry, IReadOnlyList<MapSkillRadarAxis> axes, bool showOverallPill,
        Rect overallPill)
    {
        Center = center;
        Radius = radius;
        RingGeometry = ringGeometry;
        OuterAxes = outerAxes;
        DataPoints = dataPoints;
        DataGeometry = dataGeometry;
        Axes = axes;
        ShowOverallPill = showOverallPill;
        OverallPill = overallPill;
    }
}

internal sealed class MapSkillRadarModel
{
    private const double LegacyWidth = 360;
    private const double LegacyHeight = 244;
    private const double LabelLineSpacing = 15;
    private static readonly IBrush[] MarkerBrushes =
    [
        Brush.Parse("#B58AFF"), Brush.Parse("#73B4FF"), Brush.Parse("#8BD3A8"), Brush.Parse("#FFB36B"),
        Brush.Parse("#C491E8"), Brush.Parse("#F87981"), Brush.Parse("#F4D36A")
    ];
    private readonly AxisInput[] _inputs;
    private readonly AxisText[] _text;
    private readonly string _cultureName;
    private readonly CultureInfo _culture;

    internal static MapSkillRadarModel Empty { get; } = Create(null, null, CultureInfo.InvariantCulture);

    internal IReadOnlyList<MapSkillRadarAxis> Axes
    {
        get;
    }
    internal string? OverallMsdText
    {
        get;
    }
    internal double Peak
    {
        get;
    }
    internal bool HasRadar => _inputs.Length is >= 3 and <= 7 && Peak > 0;
    internal bool ShowOverallPill
    {
        get;
    }
    internal Point[] DataPoints
    {
        get;
    }
    internal StreamGeometry[] RingGeometry
    {
        get;
    }
    internal Point[] OuterAxes
    {
        get;
    }
    internal StreamGeometry DataGeometry
    {
        get;
    }
    internal FormattedText? OverallText
    {
        get;
    }
    internal FormattedText? OverallLabel
    {
        get;
    }
    internal static Rect OverallPill => new(148, 102, 64, 40);

    private MapSkillRadarModel(AxisInput[] inputs, string? overallMsdText, CultureInfo culture)
    {
        _inputs = inputs;
        _cultureName = culture.Name;
        _culture = culture;
        OverallMsdText = NormalizeOverall(overallMsdText);
        Peak = inputs.Select(axis => axis.Value).DefaultIfEmpty().Max();
        if (OverallMsdText is { } overall)
        {
            OverallText = Format(overall, 18, Brushes.White, culture, FontWeight.Bold);
            OverallLabel = Format("MSD", 12, Brushes.White, culture, FontWeight.SemiBold);
        }

        _text = inputs.Select(axis => new AxisText(
            Format(axis.Label, 12, Brush.Parse("#F8F5F7"), culture, FontWeight.SemiBold),
            Format(axis.Value.ToString("0.00", culture), 12.5, Brush.Parse("#E8E1FF"), culture, FontWeight.SemiBold)))
            .ToArray();

        var legacy = CreateLayout(new Size(LegacyWidth, LegacyHeight), inline: false);
        Axes = legacy.Axes;
        DataPoints = legacy.DataPoints;
        RingGeometry = legacy.RingGeometry;
        OuterAxes = legacy.OuterAxes;
        DataGeometry = legacy.DataGeometry;
        ShowOverallPill = legacy.ShowOverallPill;
    }

    internal static MapSkillRadarModel Create(IEnumerable<SkillMetric>? skills, string? overallMsdText, CultureInfo culture) =>
        new(PrepareInputs(skills, culture), overallMsdText, culture);

    internal bool Matches(IEnumerable<SkillMetric>? skills, string? overallMsdText, CultureInfo culture)
    {
        if (_cultureName != culture.Name || OverallMsdText != NormalizeOverall(overallMsdText))
        {
            return false;
        }

        var inputs = PrepareInputs(skills, culture);
        return _inputs.AsSpan().SequenceEqual(inputs);
    }

    internal bool EquivalentTo(MapSkillRadarModel other) =>
        _cultureName == other._cultureName && OverallMsdText == other.OverallMsdText &&
        _inputs.AsSpan().SequenceEqual(other._inputs);

    internal MapSkillRadarLayout CreateLayout(Size size, bool inline)
    {
        if (!HasRadar || size.Width <= 0 || size.Height <= 0)
        {
            return MapSkillRadarLayout.Empty;
        }

        var center = new Point(size.Width / 2, size.Height / 2);
        var radius = Math.Min(inline ? 104 : 76,
            Math.Min(center.Y - 42, center.X - 94));
        radius = Math.Min(radius, MaxSafeRadius(size, center));
        if (!double.IsFinite(radius) || radius <= 0)
        {
            return MapSkillRadarLayout.Empty;
        }

        var count = _inputs.Length;
        var ringGeometry = new[] { 0.25, 0.5, 0.75, 1 }
            .Select(ring => Enumerable.Range(0, count)
                .Select(index => At(index, count, radius * ring, center)).ToArray())
            .Select(Polygon).ToArray();
        var outerAxes = Enumerable.Range(0, count).Select(index => At(index, count, radius, center)).ToArray();
        var dataPoints = _inputs.Select((axis, index) =>
            At(index, count, radius * Ratio(axis.Value, Peak), center)).ToArray();
        var dataGeometry = Polygon(dataPoints);
        var axes = _inputs.Select((axis, index) =>
            PrepareAxis(axis, _text[index], index, count, dataPoints[index], radius, center)).ToArray();
        var pill = new Rect(center.X - 32, center.Y - 20, 64, 40);
        var showPill = !inline && OverallText is not null &&
            dataPoints.Min(point => Distance(point, center)) * Math.Cos(Math.PI / count) >= 41;
        return new(center, radius, ringGeometry, outerAxes, dataPoints, dataGeometry, axes, showPill, pill);
    }

    private double MaxSafeRadius(Size size, Point center)
    {
        var maxRadius = double.PositiveInfinity;
        for (var index = 0; index < _inputs.Length; index++)
        {
            var angle = -Math.PI / 2 + 2 * Math.PI * index / _inputs.Length;
            var dx = Math.Cos(angle);
            var dy = Math.Sin(angle);
            var textWidth = Math.Max(_text[index].Label.Width, _text[index].Value.Width);
            if (dx > 0.1)
            {
                maxRadius = Math.Min(maxRadius, (size.Width - center.X - textWidth) / dx - 12);
            }
            else if (dx < -0.1)
            {
                maxRadius = Math.Min(maxRadius, (center.X - textWidth) / -dx - 12);
            }
            else
            {
                maxRadius = Math.Min(maxRadius, 2 * Math.Min(center.X, size.Width - center.X) - textWidth);
            }

            if (dy < -0.1)
            {
                maxRadius = Math.Min(maxRadius, (center.Y - LabelLineSpacing) / -dy - 24);
            }
            else if (dy > 0.1)
            {
                maxRadius = Math.Min(maxRadius, (size.Height - center.Y - _text[index].Value.Height) / dy - 24);
            }
            else
            {
                maxRadius = Math.Min(maxRadius, 2 * Math.Min(center.Y, size.Height - center.Y) -
                    LabelLineSpacing - _text[index].Value.Height - 48);
            }
        }

        return maxRadius;
    }

    private static AxisInput[] PrepareInputs(IEnumerable<SkillMetric>? skills, CultureInfo culture) => skills?
        .Where(skill => !MapChip.IsOverall(skill) && !string.IsNullOrWhiteSpace(skill.Label) &&
            skill.Value is double value && double.IsFinite(value) && value >= 0)
        .Select(skill => new AxisInput(skill.Label, skill.Value!.Value, skill.Value.Value.ToString("0.00", culture)))
        .ToArray() ?? [];
    private static string? NormalizeOverall(string? text) =>
        string.IsNullOrWhiteSpace(text) || text == "—" ? null : text;

    private static MapSkillRadarAxis PrepareAxis(AxisInput axis, AxisText text, int index, int count,
        Point position, double radius, Point center)
    {
        var angle = -Math.PI / 2 + 2 * Math.PI * index / count;
        var dx = Math.Cos(angle);
        var dy = Math.Sin(angle);
        var labelX = center.X + dx * (radius + 12);
        var labelY = center.Y + dy * (radius + 24);
        var labelXOrigin = Math.Abs(dx) < 0.1 ? center.X - text.Label.Width / 2 : dx > 0 ? labelX : labelX - text.Label.Width;
        var valueXOrigin = Math.Abs(dx) < 0.1 ? center.X - text.Value.Width / 2 : dx > 0 ? labelX : labelX - text.Value.Width;
        return new(axis.Label, axis.Value, axis.DisplayValue, position, text.Label, text.Value,
            new Point(labelXOrigin, labelY - LabelLineSpacing),
            new Point(valueXOrigin, labelY), MarkerBrushes[index]);
    }
    private static FormattedText Format(string text, double size, IBrush brush, CultureInfo culture, FontWeight weight) =>
        new(text, culture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, weight, FontStretch.Normal), size, brush);

    private static double Ratio(double value, double peak) => value == 0 ? 0.04 : 0.22 + 0.78 * value / peak;

    private static Point At(int index, int count, double radius, Point center)
    {
        var angle = -Math.PI / 2 + 2 * Math.PI * index / count;
        return new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }

    private static double Distance(Point first, Point second) =>
        Math.Sqrt(Math.Pow(first.X - second.X, 2) + Math.Pow(first.Y - second.Y, 2));

    private static StreamGeometry Polygon(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(points[0], true);
        foreach (var point in points.Skip(1))
        {
            context.LineTo(point);
        }
        context.EndFigure(true);
        return geometry;
    }

    private readonly record struct AxisInput(string Label, double Value, string DisplayValue);
    private readonly record struct AxisText(FormattedText Label, FormattedText Value);
}

public sealed class MapSkillRadar : Control
{
    private static readonly IBrush Panel = Brush.Parse("#D014121D");
    private static readonly IBrush CenterPanel = Brush.Parse("#E814121D");
    private static readonly IBrush PolygonFill = Brush.Parse("#509C6BFF");
    private static readonly IPen GridPen = new Pen(Brush.Parse("#45FFFFFF"), 0.8);
    private static readonly IPen DataPen = new Pen(Brush.Parse("#D6B8FF"), 2);
    private static readonly IPen PointPen = new Pen(Brushes.White, 1);
    private MapSkillRadarModel _model = MapSkillRadarModel.Empty;
    private MapSkillRadarLayout _layout = MapSkillRadarLayout.Empty;
    private bool _inlineMode;

    internal bool HasRadar => _model.HasRadar;
    internal MapSkillRadarLayout CurrentLayout => _layout;

    internal bool InlineMode
    {
        get => _inlineMode;
        set
        {
            if (_inlineMode == value)
            {
                return;
            }

            _inlineMode = value;
            RebuildLayout();
        }
    }

    public MapSkillRadar()
    {
        SizeChanged += (_, _) => RebuildLayout();
    }

    internal void SetModel(MapSkillRadarModel model)
    {
        if (_model.EquivalentTo(model))
        {
            return;
        }

        _model = model;
        RebuildLayout();
    }

    private void RebuildLayout()
    {
        _layout = _model.CreateLayout(Bounds.Size, _inlineMode);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (!_inlineMode)
        {
            if (bounds.Width < 360 || bounds.Height < 244)
            {
                return;
            }

            context.DrawRectangle(Panel, null, new RoundedRect(bounds, 12));
        }

        if (!_model.HasRadar || _layout.Radius <= 0)
        {
            return;
        }

        foreach (var ring in _layout.RingGeometry)
        {
            context.DrawGeometry(null, GridPen, ring);
        }
        foreach (var endpoint in _layout.OuterAxes)
        {
            context.DrawLine(GridPen, _layout.Center, endpoint);
        }
        context.DrawGeometry(PolygonFill, DataPen, _layout.DataGeometry);
        foreach (var axis in _layout.Axes)
        {
            context.DrawEllipse(axis.MarkerBrush, PointPen, axis.Position, 3.5, 3.5);
        }
        if (!_inlineMode && _layout.ShowOverallPill && _model.OverallText is { } overall &&
            _model.OverallLabel is { } label)
        {
            context.DrawRectangle(CenterPanel, null, new RoundedRect(_layout.OverallPill, 8));
            context.DrawText(overall, new Point(_layout.OverallPill.Center.X - overall.Width / 2,
                _layout.OverallPill.Y + 1));
            context.DrawText(label, new Point(_layout.OverallPill.Center.X - label.Width / 2,
                _layout.OverallPill.Y + 25));
        }
        foreach (var axis in _layout.Axes)
        {
            context.DrawText(axis.LabelText, axis.LabelOrigin);
            context.DrawText(axis.ValueText, axis.ValueOrigin);
        }
    }
}

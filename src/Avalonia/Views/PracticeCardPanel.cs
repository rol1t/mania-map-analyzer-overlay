using Avalonia;
using Avalonia.Controls;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed class PracticeCardPanel : WrapPanel
{
    public static readonly StyledProperty<double> PreferredCardWidthProperty =
        AvaloniaProperty.Register<PracticeCardPanel, double>(nameof(PreferredCardWidth), 490,
            validate: width => double.IsFinite(width) && width > 0);

    public double PreferredCardWidth
    {
        get => GetValue(PreferredCardWidthProperty);
        set => SetValue(PreferredCardWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsFinite(availableSize.Width))
        {
            var columns = Math.Clamp((int)(availableSize.Width / PreferredCardWidth), 1, 3);
            SetCurrentValue(ItemWidthProperty, Math.Floor(availableSize.Width / columns));
        }
        return base.MeasureOverride(availableSize);
    }
}

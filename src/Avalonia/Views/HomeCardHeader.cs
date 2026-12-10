using Avalonia;
using Avalonia.Controls;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

// Measure at the thumbnail's minimum size so artwork never raises the scrolling threshold.
// Arrange a larger square when the recommendation row receives extra height.
public sealed class HomeCardHeader : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var cover = Children[0];
        var details = Children[1];
        cover.Measure(new Size(MinHeight, MinHeight));
        details.Measure(new Size(Math.Max(0, availableSize.Width - MinHeight - Gap), availableSize.Height));
        return new Size(MinHeight + Gap + details.DesiredSize.Width, Math.Max(MinHeight, details.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var side = Math.Min(finalSize.Height, Math.Clamp(finalSize.Width * 0.22, MinHeight, 96));
        var details = Children[1];
        details.Measure(new Size(Math.Max(0, finalSize.Width - side - Gap), double.PositiveInfinity));
        if (details.DesiredSize.Height > finalSize.Height)
        {
            side = MinHeight;
            details.Measure(new Size(Math.Max(0, finalSize.Width - side - Gap), double.PositiveInfinity));
        }
        Children[0].Arrange(new Rect(0, (finalSize.Height - side) / 2, side, side));
        details.Arrange(new Rect(side + Gap, 0, Math.Max(0, finalSize.Width - side - Gap), finalSize.Height));
        return finalSize;
    }
}

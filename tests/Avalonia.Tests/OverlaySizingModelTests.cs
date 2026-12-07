using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class OverlaySizingModelTests
{
    [Fact]
    public void GeometryIsAlreadyInWindowUnitsAndOldReportsAreIgnored()
    {
        const string report = "4:9:125:1350:940:nw:1";

        Assert.True(OverlayGeometry.TryRead(report, 4, 8, out var geometry));
        Assert.Equal(new Size(1350, 940), geometry.ClientSize);
        Assert.Equal(125, geometry.ScalePercent);
        Assert.Equal("nw", geometry.Direction);
        Assert.True(geometry.Commit);
        Assert.False(OverlayGeometry.TryRead(report, 5, 0, out _));
        Assert.False(OverlayGeometry.TryRead(report, 4, 9, out _));
    }

    [Fact]
    public void NorthwestResizePreservesTheOppositeCornerAtFractionalDpi()
    {
        var workArea = new PixelRect(-2560, 0, 2560, 1400);

        var position = OverlaySizingModel.FitPosition(
            new PixelPoint(-1700, 330), new Size(800, 500), new Size(840, 600), workArea, 1.25, "nw");

        Assert.Equal(new PixelPoint(-1750, 205), position);
    }

    [Fact]
    public void GrowingTheCardKeepsItInsideTheCurrentMonitor()
    {
        var workArea = new PixelRect(-1920, 0, 1920, 1040);
        var limit = OverlaySizingModel.ViewportLimit(workArea, 1.5);
        var size = OverlaySizingModel.FitSize(new Size(1944, 1296), limit);

        Assert.Equal(new Size(1278, 691), limit);
        Assert.Equal(new Size(1037, 691), size);
        Assert.Equal(new PixelPoint(-1556, 3), OverlaySizingModel.FitPosition(
            new PixelPoint(-500, 950), new Size(400, 300), size, workArea, 1.5));
    }

    [Fact]
    public void OverlayCardLeavesRoomForTheMacToolbarInDesktopPoints()
    {
        var workArea = new PixelRect(0, 0, 1280, 700);
        var limit = OverlaySizingModel.ViewportLimit(workArea, 1, reservedHeight: 36);

        Assert.Equal(new Size(1278, 662), limit);
    }
}

using System;
using System.Globalization;
using Avalonia;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class OverlaySizingModel
{
    internal static Size ViewportLimit(PixelRect workArea, double dpiScale, double reservedHeight = 0) =>
        new(Math.Max(1, Math.Floor(workArea.Width / dpiScale) - 2),
            Math.Max(1, Math.Floor(workArea.Height / dpiScale) - 2 - reservedHeight));

    internal static Size FitSize(Size size, Size limit)
    {
        var scale = Math.Min(1, Math.Min(limit.Width / size.Width, limit.Height / size.Height));
        return new Size(Math.Ceiling(size.Width * scale), Math.Ceiling(size.Height * scale));
    }

    internal static PixelPoint FitPosition(
        PixelPoint position,
        Size previous,
        Size next,
        PixelRect workArea,
        double dpiScale,
        string direction = "")
    {
        var width = (int)Math.Ceiling(next.Width * dpiScale);
        var height = (int)Math.Ceiling(next.Height * dpiScale);
        var x = position.X + (direction.Contains('w') ? (int)Math.Ceiling(previous.Width * dpiScale) - width : 0);
        var y = position.Y + (direction.Contains('n') ? (int)Math.Ceiling(previous.Height * dpiScale) - height : 0);
        return new PixelPoint(
            Math.Clamp(x, workArea.X, Math.Max(workArea.X, workArea.Right - width)),
            Math.Clamp(y, workArea.Y, Math.Max(workArea.Y, workArea.Bottom - height)));
    }
}

internal readonly record struct OverlayGeometry(long Sequence, int ScalePercent, Size ClientSize, string Direction, bool Commit)
{
    internal const string Prefix = "overlay:geometry:";

    internal static bool TryRead(string payload, long layoutId, long lastSequence, out OverlayGeometry geometry)
    {
        geometry = default;
        var parts = payload.Split(':');
        if (parts.Length != 7 || layoutId == 0 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id != layoutId ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) || sequence <= lastSequence ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var scale) || scale is < 50 or > 180 ||
            !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width is < 1 or > 16384 ||
            !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var height) || height is < 1 or > 16384 ||
            parts[5] is not ("" or "n" or "s" or "w" or "e" or "nw" or "ne" or "sw" or "se") ||
            parts[6] is not ("0" or "1"))
        {
            return false;
        }

        geometry = new OverlayGeometry(sequence, scale, new Size(width, height), parts[5], parts[6] == "1");
        return true;
    }
}

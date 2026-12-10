using System.Globalization;

namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public readonly record struct PpRange(int Minimum, int? Maximum)
{
    internal const int InputMaximum = 100000;
    internal static PpRange Default => new(100, 200);
    internal bool Contains(int pp) => pp >= Minimum && (Maximum is null || pp <= Maximum);

    internal PpRange Normalize()
    {
        var minimum = Math.Clamp(Minimum, 1, InputMaximum);
        return new(minimum, Maximum is { } maximum ? Math.Clamp(maximum, minimum, InputMaximum) : null);
    }

    internal static PpRange FromOldTarget(decimal value) =>
        new((int)Math.Round(Math.Clamp(value, 1, InputMaximum)), null);

    internal string Format(CultureInfo culture) => Maximum is { } maximum
        ? UiText.Format("practice.pp_range_value", Minimum.ToString("N0", culture), maximum.ToString("N0", culture))
        : UiText.Format("practice.pp_range_from", Minimum.ToString("N0", culture));
}

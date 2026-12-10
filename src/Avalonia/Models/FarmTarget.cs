namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public readonly record struct FarmTarget(int Pp, decimal Accuracy)
{
    internal static FarmTarget Default => new(100, 97m);

    internal FarmTarget Normalize() => new(Math.Clamp(Pp, 1, PpRange.InputMaximum), Math.Clamp(Math.Round(Accuracy, 2), 80.01m, 99.5m));
}

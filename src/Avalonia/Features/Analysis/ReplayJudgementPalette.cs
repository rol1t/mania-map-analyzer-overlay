namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class ReplayJudgementPalette
{
    private static readonly string[] _osu = ["#55D6E8", "#45B8F5", "#B7E64B", "#70CB55", "#FFD04A", "#FF526B"];

    internal static string ForOsu(int index) => _osu[index];
}

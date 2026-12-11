using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class EtternaOverallDiagnosticsTests
{
    [Fact]
    public void ControlReportSeparatesFormulaFromScaling()
    {
        using var report = new StringWriter();
        EtternaOverallDiagnostics.WriteControlComparison(report);
        var text = report.ToString();

        Assert.Contains("Local mean of seven (Etterna Overall): 20.3243", text);
        Assert.Contains("Local best six, no LN: 21.2333", text);
        Assert.Contains("Tracker mean of seven, no LN: 20.0457", text);
        Assert.Contains("Tracker best six, no LN: 20.9300", text);
        Assert.Contains("Tracker best six, with independent LN 19.98: 21.1000", text);
        Assert.Contains("Local mean of seven, 1.05 -> 1.04: 20.1307", text);
        Assert.Contains("Tracker mean of seven, 1.04 -> 1.05: 20.2385", text);
    }

    [Fact]
    public void BestSixIgnoresOverallAndRequiresEvidenceFromRice()
    {
        var ratings = new Dictionary<string, double>
        {
            ["Overall"] = 99,
            ["EtternaOverall"] = 98,
            ["pattern:ln"] = 30,
            ["Stream"] = 0.9,
            ["Technical"] = double.NaN,
            ["Chordjack"] = double.PositiveInfinity
        };
        Assert.Null(EtternaOverallDiagnostics.BestSix4K(ratings));
        ratings["Stream"] = 20;
        Assert.Equal(25d, EtternaOverallDiagnostics.BestSix4K(ratings));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WeakLnCannotLowerTheComparison(bool full)
    {
        var ratings = new Dictionary<string, double> { ["Stream"] = 20, ["Jumpstream"] = 24 };
        if (full)
        {
            ratings["Handstream"] = 19;
            ratings["Stamina"] = 22;
            ratings["JackSpeed"] = 14;
            ratings["Chordjack"] = 21;
            ratings["Technical"] = 20;
        }

        var baseline = EtternaOverallDiagnostics.BestSix4K(ratings);
        ratings["pattern:ln"] = 10;
        Assert.Equal(baseline, EtternaOverallDiagnostics.BestSix4K(ratings));
        ratings["pattern:ln"] = 30;
        Assert.True(EtternaOverallDiagnostics.BestSix4K(ratings) > baseline);
    }
}

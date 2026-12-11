using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class PracticePersonalizationTests
{
    internal static RatingProfile Nb4Player(double overall = 20.32) =>
        new(overall, [21.39f, 21.74f, 19.93f, 22.31f, 14.87f, 19.64f, 22.39f], 10);

    internal static double[] Nb4Demands() => [18.9, 24.4565, 13.78, 24.5641, 12.9, 15.3671, 18.66];

    [Fact]
    public void Nb4RetainsTheExistingSkillCalculationIndependentlyOfOverall()
    {
        var estimate = Assert.IsType<ManiaMapAnalyzerOverlay.Core.Analysis.PracticeEstimate>(
            PracticeAdvisor.Estimate(Nb4Player(), Nb4Demands()));

        Assert.Equal("dont-even-try", estimate.Tier);
        Assert.Equal("Jumpstream", estimate.Skill);
        Assert.Equal(-2.7165, estimate.Margin, 4);
        Assert.Equal(estimate, PracticeAdvisor.Estimate(Nb4Player(21.1), Nb4Demands()));
        Assert.Null(PracticeAdvisor.Estimate(Nb4Player() with
        {
            Charts = 2
        }, Nb4Demands()));
    }

    [Theory]
    [InlineData(8, "passable")]
    [InlineData(11, "clearable")]
    [InlineData(7.99f, "dont-even-try")]
    [InlineData(10.99f, "passable")]
    public void SubstantialDemandCutoffAndExistingTierBoundariesAreStable(float skill, string tier)
    {
        var estimate = PracticeAdvisor.Estimate(new(0, [skill, 0, 0, 0, 0, 0, 9], 3), [10, 6.999, 0, 0, 0, 0, 7]);

        Assert.NotNull(estimate);
        Assert.Equal(tier, estimate.Tier);
        var boundary = PracticeAdvisor.Estimate(new(0, [12, 0, 0, 0, 0, 0, 6], 3), [10, 6.999, 0, 0, 0, 0, 7]);
        Assert.Equal("Technical", boundary?.Skill);
    }
}

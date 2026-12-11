using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Views;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

[Collection("Headless dashboard")]
public sealed class MapSkillRadarTests
{
    private static readonly System.Globalization.CultureInfo Culture =
        System.Globalization.CultureInfo.GetCultureInfo("en-US");
    private static readonly string[] FourKeyLabels =
        ["Stream", "Jumpstream", "Handstream", "Stamina", "JackSpeed", "Chordjack", "Technical"];
    private static readonly string[] FourValidLabels = ["Stream", "Jumpstream", "Handstream", "Stamina"];
    private static readonly double[] FourKeyValues = [16.82, 18.42, 18.02, 22.03, 10.90, 14.18, 21.93];
    private static readonly double[] ExpectedRadii = [61.98, 66.29, 65.21, 76.00, 46.05, 54.88, 75.73];
    private static readonly string[] SevenKeyLabels = ["Chordstream", "Bracket", "Jack", "Technical", "Delay"];

    [Fact]
    public async Task KeepsSkillOrderAndProjectsRawMsdValuesToExpectedRadii()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var skills = FourKeyValues.Select((value, index) => new SkillMetric
            {
                Id = $"skill-{index}",
                Label = FourKeyLabels[index],
                Value = value,
                NormalizedValue = index / 10d
            }).Prepend(new SkillMetric { Id = "overall", Label = "Overall", Value = 22.28 });

            var model = MapSkillRadarModel.Create(skills, "22.28", Culture);

            Assert.True(model.HasRadar);
            Assert.Equal("22.28", model.OverallMsdText);
            Assert.Equal(FourKeyLabels, model.Axes.Select(axis => axis.Label));
            for (var index = 0; index < ExpectedRadii.Length; index++)
            {
                Assert.Equal(ExpectedRadii[index], Radius(model.DataPoints[index]), 2);
            }
            Assert.True(model.ShowOverallPill);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OmitsInvalidValuesAndDoesNotInventMissingAxes()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var skills = new[]
            {
                Skill("Stream", 1), Skill("Jumpstream", 2), Skill("Handstream", 3), Skill("Stamina", 4),
                Skill("JackSpeed", double.NaN), Skill("Chordjack", double.PositiveInfinity), Skill("Technical", -1)
            };

            var model = MapSkillRadarModel.Create(skills, null, Culture);

            Assert.True(model.HasRadar);
            Assert.Equal(FourValidLabels, model.Axes.Select(axis => axis.Label));
            Assert.False(model.ShowOverallPill);
            Assert.False(MapSkillRadarModel.Create(Enumerable.Repeat(Skill("Skill", 1), 8), "22.28", Culture).HasRadar);
            Assert.False(MapSkillRadarModel.Create(Enumerable.Repeat(Skill("Skill", 0), 7), "22.28", Culture).HasRadar);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ClearingPendingAnalysisRemovesAllRadarData()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var populated = MapSkillRadarModel.Create(SevenSkills(), "22.28", Culture);
            Assert.True(populated.HasRadar);

            var pending = MapSkillRadarModel.Create(null, null, Culture);

            Assert.False(pending.HasRadar);
            Assert.Empty(pending.Axes);
            Assert.Null(pending.OverallMsdText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HomeClearsBothRadarControlsWhileTheSelectedMapIsReanalysed()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var home = new HomeView();
            var window = new Window { Content = home, Width = 1500, Height = 800 };
            window.Show();
            try
            {
                home.ApplyLayout(HomePreset.Balance, HomeLayout.Default(HomePreset.Balance));
                var skills = SevenSkills().Prepend(Skill("Overall", 22.28)).ToArray();
                var view = new OverlayViewState
                {
                    GameClient = "lazer",
                    Beatmap = new() { Id = "123", Title = "Selected chart" },
                    Skills = skills
                };
                var frame = new LocalGameFrame(true, "tracker.local_ready", view);
                home.SetFrame(frame);
                window.UpdateLayout();

                var inline = home.FindControl<MapSkillRadar>("InlineSkillRadar")!;
                var flyout = home.FindControl<MapSkillRadar>("FlyoutSkillRadar")!;
                Assert.True(inline.HasRadar);
                Assert.True(flyout.HasRadar);

                home.SetFrame(frame with
                {
                    View = view with
                    {
                        AnalysisPending = true
                    }
                });

                Assert.False(inline.HasRadar);
                Assert.False(flyout.HasRadar);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HomeMovesTheRadarToAFlyoutBelowTheInlineThreshold()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var home = new HomeView();
            var window = new Window { Content = home, Width = 1200, Height = 720 };
            window.Show();
            try
            {
                home.ApplyLayout(HomePreset.Balance, HomeLayout.Default(HomePreset.Balance));
                home.SetFrame(new(true, "tracker.local_ready", new OverlayViewState
                {
                    GameClient = "lazer",
                    Beatmap = new() { Id = "123", Title = "Selected chart" },
                    Skills = SevenSkills().Prepend(Skill("Overall", 22.28)).ToArray()
                }));
                var banner = home.FindControl<Border>("CoverBanner")!;
                var inline = home.FindControl<MapSkillRadar>("InlineSkillRadar")!;
                var showSkills = home.FindControl<Button>("ShowSkills")!;
                var chartToggle = home.FindControl<Button>("ToggleDifficultyChart")!;
                window.UpdateLayout();

                banner.Width = 680;
                banner.Height = 260;
                window.UpdateLayout();
                Assert.True(inline.IsVisible);
                Assert.True(showSkills.IsVisible);
                Assert.Equal(0, Grid.GetRow(home.FindControl<Border>("SongTitlePlate")!));

                banner.Width = 679;
                window.UpdateLayout();
                Assert.False(inline.IsVisible);
                Assert.True(showSkills.IsVisible);
                Assert.Equal(0, Grid.GetRow(home.FindControl<Border>("SongTitlePlate")!));

                banner.Width = 680;
                banner.Height = 259;
                window.UpdateLayout();
                Assert.False(inline.IsVisible);
                Assert.True(showSkills.IsVisible);

                banner.Width = 520;
                banner.Height = 120;
                window.UpdateLayout();
                Assert.True(showSkills.IsVisible);
                Assert.False(chartToggle.IsVisible);
                var center = showSkills.TranslatePoint(new Point(showSkills.Bounds.Width / 2,
                    showSkills.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
                Assert.True(showSkills.Flyout!.IsOpen);
                showSkills.Flyout.IsOpen = false;
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task UsesTheExpectedInlineRadarGeometryAtTheReferenceSize()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var model = MapSkillRadarModel.Create(SevenSkills(), "22.28", Culture);
            var layout = model.CreateLayout(new Size(392, 282), inline: true);

            Assert.Equal(392, MapSkillRadarDisplay.InlineColumnWidth(1120), 2);
            Assert.Equal(new Point(196, 141), layout.Center);
            Assert.Equal(99, layout.Radius, 2);
            Assert.Equal(7, layout.Axes.Count);
            Assert.False(layout.ShowOverallPill);
            Assert.All(layout.Axes, axis =>
            {
                Assert.InRange(axis.LabelOrigin.X, 0, 392 - axis.LabelText.Width);
                Assert.InRange(axis.ValueOrigin.X, 0, 392 - axis.ValueText.Width);
                Assert.InRange(axis.LabelOrigin.Y, 0, 282 - axis.LabelText.Height);
                Assert.InRange(axis.ValueOrigin.Y, 0, 282 - axis.ValueText.Height);
            });
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShrinksRadarRadiusForLongLabelsWithoutClippingText()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var skills = Enumerable.Range(0, 7).Select(index => Skill(
                $"Extended skill label {index}", 10 + index)).ToArray();
            var layout = MapSkillRadarModel.Create(skills, null, Culture)
                .CreateLayout(new Size(392, 282), inline: true);

            Assert.InRange(layout.Radius, 1, 98.99);
            Assert.All(layout.Axes, axis =>
            {
                Assert.InRange(axis.LabelOrigin.X, 0, 392 - axis.LabelText.Width);
                Assert.InRange(axis.ValueOrigin.X, 0, 392 - axis.ValueText.Width);
                Assert.InRange(axis.LabelOrigin.Y, 0, 282 - axis.LabelText.Height);
                Assert.InRange(axis.ValueOrigin.Y, 0, 282 - axis.ValueText.Height);
            });
        }, CancellationToken.None);
    }
    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 6)]
    public async Task SupportsSevenKeySkillOrderWithOrWithoutLn(bool includeLn, int expectedCount)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var skills = SevenKeyLabels.Select((label, index) => Skill(label, index + 1)).ToList();
            if (includeLn)
            {
                skills.Add(Skill("LN", 6));
            }

            var model = MapSkillRadarModel.Create(skills, null, Culture);

            Assert.True(model.HasRadar);
            Assert.Equal(expectedCount, model.Axes.Count);
            Assert.Equal(skills.Select(skill => skill.Label), model.Axes.Select(axis => axis.Label));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(680, 260, true, true)]
    [InlineData(1920, 1080, true, true)]
    [InlineData(679, 260, false, true)]
    [InlineData(680, 259, false, true)]
    [InlineData(520, 120, false, true)]
    public void SelectsInlineOrFlyoutAtTheExactCardThreshold(double width, double height, bool inline, bool button)
    {
        var display = MapSkillRadarDisplay.For(new Size(width, height), true, true, true,
            showChart: true, hasTimeline: true, hasRadar: true);

        Assert.Equal(inline, display.ShowInlineRadar);
        Assert.Equal(button, display.ShowSkillsButton);

        Assert.True(display.EnableChartToggle);
    }

    [Fact]
    public void HidingChartsKeepsCompactRadarButtonButReleasesWideColumn()
    {
        var narrow = MapSkillRadarDisplay.For(new Size(520, 120), true, true, true,
            showChart: false, hasTimeline: false, hasRadar: true);
        var wide = MapSkillRadarDisplay.For(new Size(680, 260), true, true, true,
            showChart: false, hasTimeline: true, hasRadar: true);
        var missing = MapSkillRadarDisplay.For(new Size(1400, 348), true, true, true,
            showChart: true, hasTimeline: true, hasRadar: false);

        Assert.True(narrow.ShowSkillsButton);
        Assert.False(narrow.ShowTimeline);
        Assert.False(wide.ShowInlineRadar);
        Assert.True(wide.ShowSkillsButton);
        Assert.True(wide.EnableChartToggle);
        Assert.False(missing.ShowInlineRadar);
        Assert.False(missing.ShowSkillsButton);
        Assert.True(missing.ShowTimeline);
        Assert.True(missing.EnableChartToggle);
    }

    private static SkillMetric[] SevenSkills() =>
    [
        Skill("Stream", 16.82), Skill("Jumpstream", 18.42), Skill("Handstream", 18.02),
        Skill("Stamina", 22.03), Skill("JackSpeed", 10.90), Skill("Chordjack", 14.18), Skill("Technical", 21.93)
    ];

    private static SkillMetric Skill(string label, double value) => new() { Id = label, Label = label, Value = value };
    private static double Radius(Point point) => Math.Sqrt(Math.Pow(point.X - 180, 2) + Math.Pow(point.Y - 122, 2));
}

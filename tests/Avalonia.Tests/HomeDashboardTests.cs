using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.Views;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

[CollectionDefinition("Headless dashboard", DisableParallelization = true)]
public sealed class DashboardCollection
{
}

[Collection("Headless dashboard")]
public sealed class HomeDashboardTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();

    [Theory]
    [InlineData(1, "NM", "NM")]
    [InlineData(1, "MR", "MR")]
    [InlineData(1.5, null, "DT")]
    [InlineData(.75, null, "HT")]
    [InlineData(.75, "HT,DC", "DC")]
    [InlineData(1.5, "DT,NC,MR", "NC MR")]
    [InlineData(1.1, "DT,MR", "1.1× MR")]
    [InlineData(1.1, null, "1.1×")]
    public void SpeedBadgesUseTheActualRateAndRetainRecordedMods(double rate, string? mods, string expected) =>
        Assert.Equal(expected, PlaybackModifiers.Label(rate, mods));

    [Fact]
    public void SkillBadgesKeepBothRolesAtTheSuggestedRate()
    {
        var map = Suggestion(1);
        var data = map.Entry.Data with
        {
            Skills = [1, 20, 1, 1, 1, 1, 1]
        };
        var variant = new FarmVariant(1.5, 6, 2000, 0, null, null, 0, data);
        var skills = ChartSkillChips.For(map with
        {
            Variant = variant
        });
        Assert.Equal("Jumpstream", skills.Peak);
        Assert.Equal(skills.Peak, skills.Limit);
        Assert.Equal(new[] { "chip.main_skill", "chip.limiting" }, skills.Visible.Select(c => c.HintKey));
        Assert.Null(ChartSkillChips.For(map with
        {
            Estimate = null
        }).Limit);
    }

    private static PracticeSuggestion Suggestion(int id) => new(new(
        new($"hash-{id}", $"Artist – A long map title {id} [Difficulty]", 4, 5, id, 90000, true),
        new([20, 18, 15, 17, 14, 15, 19], null, 20)), new("passable", -1, "Jumpstream"), id);

    [Fact]
    public async Task Nb4ShowsTheDurablePassAndTheSamePracticeDemandAfterALaterFailure()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var home = new HomeView();
            var window = new Window { Content = home, Width = 1400, Height = 810 };
            window.Show();
            try
            {
                home.Localize();
                var demands = PracticePersonalizationTests.Nb4Demands();
                var profile = PracticePersonalizationTests.Nb4Player();
                var estimate = PracticeAdvisor.Estimate(profile, demands);
                var data = new PracticeChartData(demands, null, 24.8862);
                const string title = "DJ Sharpnel – Cyber Inductance (Speed Up Ver.) [NB4]";
                var hash = new string('a', 64);
                var recorded = new PlayMsdHistory.PlayResult(23.45, .9382, 1, "MinaCalc", DateTimeOffset.UnixEpoch, Passed: true,
                    Replay: new(Guid.NewGuid(), hash, "", "", "Player", "", true, title, 0),
                    Chart: "osu-1938170", Keys: 4, StableAccuracy: .9461, Judgements: new(4400, 400, 131, 0, 0, 22));
                HomePracticeContext Context(params PlayMsdHistory.PlayResult[] plays) => new(null, "Player", 4,
                    false, false, PpRange.Default, null, new HomeAttemptHistory(plays, "Player", LocalLibrary.OsuMania));
                var view = new OverlayViewState
                {
                    GameClient = "lazer",
                    Beatmap = new() { Id = "1938170", Title = title, OverallDifficulty = 8 },
                    Difficulty = new()
                    {
                        Keys = 4,
                        ChartRate = 1,
                        ChartMods = "",
                        LnPercent = 1.01,
                        Practice = estimate,
                        PersonalPractice = PracticePersonalization.Describe(null, estimate, data, profile)
                    },
                    Gameplay = new() { IsPlaying = true }
                };
                var frame = new LocalGameFrame(true, "tracker.local_ready", view, FileHash: hash);
                home.SetFrame(frame);
                home.SetContext(Context());
                var chips = home.FindControl<ItemsControl>("ChartChips")!;
                Assert.DoesNotContain(chips.Items.Cast<MapChip>(), chip => chip.Label == UiText.Get("history.passed"));

                home.SetContext(Context(recorded));
                var attained = chips.Items.Cast<MapChip>().ToArray();
                Assert.Contains(attained, chip => chip.Label == UiText.Get("history.passed"));
                Assert.Contains(attained, chip => chip.Label == UiText.Get("practice.tier_dont-even-try"));
                Assert.Contains(attained, chip => chip.Label == UiText.Format("practice.main_value", "Stamina"));
                Assert.Contains(attained, chip => chip.Label == UiText.Format("practice.limiting_value", "Jumpstream"));
                var facts = home.FindControl<TextBlock>("ResultFacts")!;
                var culture = System.Globalization.CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
                var gap = UiText.Format("practice.goal_points", 1.39.ToString("0.00", culture));
                Assert.Contains(gap, facts.Text);
                Assert.Contains(UiText.Format("history.stable_acc", 94.61.ToString("0.00", culture) + "%"), facts.Text);
                Assert.Equal(93.82.ToString("0.00", culture) + "%", home.FindControl<TextBlock>("ResultAccuracy")!.Text);

                var failed = recorded with
                {
                    Passed = false,
                    Accuracy = .97,
                    StableAccuracy = .97,
                    Msd = null,
                    CapturedAt = recorded.CapturedAt.AddHours(1),
                    Replay = recorded.Replay! with
                    {
                        Id = Guid.NewGuid(),
                        Passed = false
                    }
                };
                home.SetContext(Context(recorded, failed));
                Assert.Contains(chips.Items.Cast<MapChip>(), chip => chip.Label == UiText.Get("history.passed"));
                Assert.Equal(UiText.Get("history.failed"), home.FindControl<TextBlock>("Outcome")!.Text);
                Assert.Contains(gap, facts.Text);
                home.SetContext(Context(recorded, failed) with
                {
                    Personalize = false
                });
                Assert.DoesNotContain(chips.Items.Cast<MapChip>(), chip => chip.Label == UiText.Get("history.passed"));

                var cleared = recorded with
                {
                    Accuracy = .97,
                    StableAccuracy = .97,
                    Msd = 24.2,
                    CapturedAt = recorded.CapturedAt.AddHours(2),
                    Replay = recorded.Replay! with
                    {
                        Id = Guid.NewGuid()
                    }
                };
                home.SetContext(Context(cleared) with
                {
                    Personalize = false
                });
                Assert.DoesNotContain(UiText.Get("practice.goal_pass"), facts.Text);
                Assert.DoesNotContain(UiText.Get("practice.goal_clear"), facts.Text);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HomeShowsArchivedLazerAccuracyWhenProgressContextAndMapArriveInEitherOrder(bool mapFirst)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            const string title = "you – Texture Garden [illustration.]";
            const string sha256 = "2575eca3d31abeeb2250f777ddd5ea4cc1307ef102a09be97075c891dee62448";
            const string md5 = "3DA020A160AD939B7DC27DD28916E542";
            var archived = new PlayMsdHistory.PlayResult(19.458301544189453, .948390140346739, 1, "MinaCalc",
                new DateTimeOffset(2026, 11, 27, 11, 41, 56, TimeSpan.Zero), Passed: true,
                Replay: new(Guid.NewGuid(), sha256, "", "", "Rolit", "", true, title, 809615, "lazer")
                {
                    BeatmapMd5 = md5,
                    ModsKnown = false
                },
                Chart: "osu-5615896", Keys: 4, StableAccuracy: .9556354916067147,
                Judgements: new(1071, 811, 147, 33, 9, 14));
            PlayMsdHistory.PlayResult[] archive = [archived];
            var report = LocalProgressReport.Build(archive, "Rolit", 4, TimeZoneInfo.Utc, "test");
            Assert.Same(archived, Assert.Single(report.Charts).Attempts[0]);
            var attempts = HomeAttemptHistory.For(archive, "Rolit", LocalLibrary.OsuMania);
            var context = new HomePracticeContext(report, "Rolit", 4, false, false, PpRange.Default, null,
                attempts, Personalize: false);
            var frame = new LocalGameFrame(true, "tracker.local_ready", new OverlayViewState
            {
                GameClient = "lazer",
                Beatmap = new() { Id = "5615896", Title = title },
                Difficulty = new()
                {
                    Keys = 4,
                    ChartRate = 1,
                    ChartMods = "",
                    PersonalPractice = new()
                    {
                        Goal = "pass"
                    }
                }
            }, FileHash: sha256, BeatmapChecksum: md5);
            var home = new HomeView();
            home.Localize();

            if (mapFirst)
            {
                home.SetFrame(frame);
                home.SetContext(context);
            }
            else
            {
                home.SetContext(context);
                home.SetFrame(frame);
            }

            var culture = System.Globalization.CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
            Assert.Equal(ChartHistory.FormatDisplayAccuracy(archived, culture), home.FindControl<TextBlock>("ResultAccuracy")!.Text);
            Assert.Equal(UiText.Get("home.other_variant"), home.FindControl<TextBlock>("ResultLabel")!.Text);
            Assert.Contains(home.FindControl<ItemsControl>("ResultChips")!.Items.Cast<MapChip>(),
                chip => chip.Label == UiText.Get("practice.conditions_unknown"));
            Assert.DoesNotContain(UiText.Get("practice.goal_pass"), home.FindControl<TextBlock>("ResultFacts")!.Text);
            Assert.True(home.FindControl<Button>("Details")!.IsVisible);

            var otherPlayer = new HomePracticeContext(null, "Guest", 4, false, false, PpRange.Default, null,
                HomeAttemptHistory.For(archive, "Guest", LocalLibrary.OsuMania), Personalize: false);
            home.SetContext(otherPlayer);
            Assert.Null(home.FindControl<TextBlock>("ResultAccuracy")!.Text);
        }, CancellationToken.None);
    }
    [Fact]
    public void CoverChartBridgesBriefDipsAndPreservesLongPauses()
    {
        var points = new DifficultyTimelinePoint[]
        {
            new() { TimeMs = 0, Value = 12 },
            new() { TimeMs = 500, Value = 0 },
            new() { TimeMs = 1000, Value = 16 },
            new() { TimeMs = 1000, Value = 15 },
            new() { TimeMs = 1500, Value = 0 },
            new() { TimeMs = 2000, Value = 0 },
            new() { TimeMs = 2500, Value = 18 },
            new() { TimeMs = 4500, Value = 0 },
            new() { TimeMs = 5000, Value = 20 }
        };

        var display = CoverDifficultyChart.PrepareDisplayPoints(new()
        {
            Points = points
        });

        Assert.Equal(new double[] { 12, 14, 16, 0, 0, 18, 0, 20 }, display.Select(point => point.Value));
        Assert.Equal(0, points[1].Value);
    }

    [Fact]
    public async Task HomeChartToggleKeepsArtworkAndWidgetSize()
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
                var artwork = Path.Combine(Path.GetTempPath(), "local-selected-map", "cover.jpg");
                var timeline = new DifficultyTimelineSnapshot
                {
                    Points = [new() { TimeMs = 0, Value = 12 }, new() { TimeMs = 500, Value = 13 }]
                };
                home.SetFrame(new(true, "tracker.local_ready", new OverlayViewState
                {
                    Beatmap = new() { Id = "123", Title = "A selected map" },
                    Difficulty = new() { RiceTimeline = timeline, LnTimeline = timeline }
                })
                {
                    Artwork = artwork
                });
                window.UpdateLayout();

                var toggle = home.FindControl<Button>("ToggleDifficultyChart")!;
                var chart = home.FindControl<Grid>("DifficultyOverArt")!;
                var cover = home.FindControl<PracticeCover>("SongArt")!;
                var widget = home.FindControl<Border>("Widget")!;
                var widgetBounds = widget.Bounds;
                var changes = new List<bool>();
                home.DifficultyChartVisibilityChanged += changes.Add;
                Assert.True(toggle.IsEffectivelyVisible && toggle.IsEffectivelyEnabled);
                Assert.Same(toggle.Parent, home.FindControl<Button>("Customize")!.Parent);
                Assert.True(chart.IsEffectivelyVisible);
                Assert.Equal(artwork, cover.Artwork);
                var banner = home.FindControl<Border>("CoverBanner")!;
                var titlePlate = home.FindControl<Border>("SongTitlePlate")!;
                var linePlot = home.FindControl<CoverDifficultyChart>("CoverDifficulty")!;
                var plotBottom = linePlot.TranslatePoint(new Point(0, linePlot.Bounds.Height), banner)!.Value.Y;
                Assert.InRange(plotBottom, banner.Bounds.Height - 1, banner.Bounds.Height);
                Assert.True(titlePlate.Bounds.Width < banner.Bounds.Width);

                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.False(chart.IsEffectivelyVisible);
                Assert.Equal(artwork, cover.Artwork);
                Assert.Equal(widgetBounds, widget.Bounds);

                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(chart.IsEffectivelyVisible);
                Assert.Equal(new[] { false, true }, changes);

                home.SetWidgetSkinEnabled(true);
                Assert.False(toggle.IsEffectivelyVisible);
                home.SetWidgetSkinEnabled(false);
                home.SetFrame(null);
                Assert.False(toggle.IsEffectivelyVisible);
                Assert.Null(cover.Artwork);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AllPresetsExpandAndScrollAtTheirMeasuredMinimum()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            var home = new HomeView();
            var caption = new WindowCaption();
            DockPanel.SetDock(caption, Dock.Top);
            var window = new Window { Content = new DockPanel { Children = { caption, home } } };
            window.Show();
            try
            {
                void ResizeHome(double width, double height)
                {
                    window.Width = width;
                    window.Height = height + caption.Bounds.Height;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                home.Localize();
                var rc = new RankEstimate { SystemId = "rc-dan", Value = "Reform 6 mid/low", IsPrimary = true };
                var ln = new RankEstimate { SystemId = "ln-dan", Value = "LN 5--" };
                var view = new OverlayViewState
                {
                    GameClient = "lazer",
                    Beatmap = new() { Id = "123", Title = "Future Dominators", Artist = "Artist", Version = "Example" },
                    Difficulty = new()
                    {
                        Keys = 4,
                        ChartRate = 1.5,
                        ChartMods = "NC",
                        StarRating = 4.3,
                        LnPercent = 19.8,
                        RiceTimeline = new()
                        {
                            Points = [new() { TimeMs = 0, Value = 10 }]
                        },
                        Practice = new("passable", -1, "Jumpstream"),
                        ScrollVelocity = new("hard", 20, 3)
                    },
                    Skills = [new() { Label = "Overall", Value = 23 }, new() { Label = "Technical", Value = 22 }],
                    Ranks = [rc, ln],
                    Gameplay = new() { IsPlaying = true }
                };
                var hash = new string('a', 64);
                home.SetFrame(new(true, "tracker.local_ready", view, FileHash: hash));
                var play = new PlayMsdHistory.PlayResult(20, .967, 1.5, "MinaCalc", DateTimeOffset.UnixEpoch, Passed: true,
                    Replay: new(Guid.Empty, hash, "", "", "Player", "NC", true, "Artist – Future Dominators [Example]", 0, "lazer"), Chart: "osu-123", Keys: 4);
                var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 5);
                var context = new HomePracticeContext(new([], [], 10, [new(DateOnly.MinValue, profile)], false, rc, ln), "Player", 4,
                    false, false, new(300, 450), null, new HomeAttemptHistory([play], "Player", LocalLibrary.OsuMania));
                home.SetContext(context);
                var details = home.FindControl<Button>("Details")!;
                var resultTitle = home.FindControl<TextBlock>("ResultTitle")!;
                Assert.True(details.IsVisible);
                Assert.Equal(play.Replay!.Title, resultTitle.Text);
                var maps = Enumerable.Range(1, 9).Select(Suggestion).ToArray();
                var farmMaps = maps[3..6].Select(map => map with { Pp = 300, PpAccuracy = 97 }).ToArray();
                home.ShowMaps(null, new(maps[..3], new(farmMaps, new(90, 400)), maps[6..]), "home.empty");
                var warmupShelf = home.FindControl<HomeShelfView>("Warmup")!;
                var passShelf = home.FindControl<HomeShelfView>("Pass")!;
                var farmShelf = home.FindControl<HomeShelfView>("Farm")!;
                var warmupFilter = warmupShelf.FindControl<CheckBox>("ExcludeCleared")!;
                var passFilter = passShelf.FindControl<CheckBox>("ExcludeCleared")!;
                var farmFilter = farmShelf.FindControl<CheckBox>("ExcludeCleared")!;
                Assert.True(warmupFilter.IsVisible);
                Assert.True(passFilter.IsVisible);
                Assert.False(farmFilter.IsVisible);
                var clearedFilterChanges = new List<(PracticeCategory Category, bool Enabled)>();
                home.ClearedFilterChanged += (category, enabled) => clearedFilterChanges.Add((category, enabled));
                warmupFilter.IsChecked = true;
                passFilter.IsChecked = true;
                Assert.Equal(new[]
                {
                    (PracticeCategory.Warmup, true),
                    (PracticeCategory.FirstPass, true)
                }, clearedFilterChanges);
                home.SetContext(context with
                {
                    ExcludeClearedWarmup = true
                });
                home.ShowMaps(null, new(maps[..3], new(farmMaps, new(90, 400)), maps[6..]), "home.empty");
                Assert.True(warmupFilter.IsChecked);
                Assert.False(passFilter.IsChecked);
                var requestedMap = 0;
                home.MapRequested += id => requestedMap = id;
                using var portrait = new WriteableBitmap(new(600, 1200), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                using var landscape = new WriteableBitmap(new(1200, 600), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                var rcValue = home.FindControl<TextBlock>("RcDan")!;
                var fullName = new TextBlock { Text = rc.Value, FontSize = rcValue.FontSize, FontFamily = rcValue.FontFamily, FontWeight = rcValue.FontWeight };
                fullName.Measure(Size.Infinity);
                foreach (var size in new[] { new Size(2048, 960), new Size(1150, 475), new Size(1600, 255),
                    new Size(650, 420), new Size(2048, 960) })
                {
                    ResizeHome(size.Width, size.Height);
                    foreach (var preset in Enum.GetValues<HomePreset>())
                    {
                        home.ApplyLayout(preset, HomeLayout.Default(preset));
                        home.FindControl<ReplayOffsetChart>("Timing")!.IsVisible = preset is not (HomePreset.Discover or HomePreset.Compact);
                        double? bannerHeight = null;
                        foreach (var artwork in new[] { portrait, landscape })
                        {
                            home.FindControl<PracticeCover>("SongArt")!.Source = artwork;
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            var scroll = home.FindControl<ScrollViewer>("HomeScroll")!;
                            Assert.True(scroll.Viewport.Height > 0);
                            Assert.InRange(scroll.Extent.Width, 1, scroll.Viewport.Width + 1);
                            var overflow = scroll.Extent.Height > scroll.Viewport.Height + 1;
                            if (size.Height == 960)
                            {
                                Assert.False(overflow, $"{preset}: {scroll.Extent} / {scroll.Viewport}");
                                Assert.Equal(0, scroll.Offset.Y);
                            }
                            if (size.Height <= 420)
                            {
                                Assert.True(overflow, $"{size} {preset}: {scroll.Extent} / {scroll.Viewport}");
                            }
                            var banner = home.FindControl<Border>("CoverBanner")!;
                            var pair = home.FindControl<Grid>("Pair")!;
                            var mapPanel = home.FindControl<Grid>("WidgetPanel")!;
                            var resultPanel = home.FindControl<Border>("Result")!;
                            if (pair.ColumnDefinitions.Count == 2)
                            {
                                Assert.True(resultPanel.Bounds.Right <= mapPanel.Bounds.Left);
                            }
                            else
                            {
                                Assert.True(resultPanel.Bounds.Bottom <= mapPanel.Bounds.Top);
                            }
                            Assert.True(banner.Bounds.Height >= banner.MinHeight);
                            Assert.True(rcValue.Bounds.Width >= fullName.DesiredSize.Width, $"{preset}: {rcValue.Bounds.Width} for {rc.Value}");
                            Assert.Equal(bannerHeight ?? banner.Bounds.Height, banner.Bounds.Height);
                            bannerHeight = banner.Bounds.Height;
                            foreach (var group in home.GetVisualDescendants().OfType<HomeShelfView>())
                            {
                                var cards = group.FindControl<ItemsControl>("Cards")!;
                                Assert.Equal(3, cards.ItemCount);
                                var bottom = cards.TranslatePoint(new Point(0, cards.Bounds.Height), home);
                                Assert.InRange(bottom!.Value.Y + scroll.Offset.Y, 1, scroll.Extent.Height + 1);
                                Assert.Contains(cards.GetVisualDescendants().OfType<TextBlock>(),
                                    t => t.Text?.Contains("Jumpstream") == true);
                            }
                            var timing = home.FindControl<ReplayOffsetChart>("Timing")!;
                            if (timing.IsVisible)
                            {
                                Assert.True(timing.Bounds.Height >= 85 && timing.Bounds.Width >= 150);
                            }
                            if (size.Height == 960 && preset == HomePreset.Balance)
                            {
                                Assert.True(banner.Bounds.Height > 180 && timing.Bounds.Height > 180,
                                    $"Banner {banner.Bounds}, timing {timing.Bounds}");
                                var row = home.GetVisualDescendants().OfType<HomeCardHeader>().First(h => h.IsEffectivelyVisible);
                                Assert.True(row.Children[0].Bounds.Width > 60, $"Artwork {row.Children[0].Bounds}");
                                var farm = home.FindControl<HomeShelfView>("Farm")!;
                                var card = farm.GetVisualDescendants().OfType<PracticeMapCard>().First();
                                var data = Assert.IsType<PracticeMapCardData>(card.DataContext);
                                Assert.Equal(data.Pp, card.FindControl<TextBlock>("PpValue")!.Text);
                                Assert.Equal(data.Accuracy, card.FindControl<TextBlock>("TargetAccuracy")!.Text);
                                Assert.Equal(data.Metrics, card.FindControl<TextBlock>("Metrics")!.Text);
                                Assert.NotNull(card.FindControl<Button>("CardDetailsButton")!.Flyout);
                                card.FindControl<Button>("OpenButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                                Assert.Equal(data.OnlineId, requestedMap);
                                var shelves = home.FindControl<Grid>("Shelves")!;
                                Assert.InRange(shelves.TranslatePoint(new Point(0, shelves.Bounds.Height), home)!.Value.Y, size.Height - 12, size.Height);
                            }
                            if (size.Height == 960 && preset == HomePreset.Board)
                            {
                                var farm = home.FindControl<HomeShelfView>("Farm")!;
                                var cards = farm.FindControl<ItemsControl>("Cards")!;
                                var row = cards.GetVisualDescendants().OfType<PracticeMapCard>()
                                    .Select(card => card.TranslatePoint(new Point(0, 0), cards)!.Value).OrderBy(point => point.X).ToArray();
                                Assert.Equal(3, row.Length);
                                Assert.Equal(row[0].Y, row[2].Y);
                                Assert.True(row[2].X > row[0].X);
                            }
                            if (overflow)
                            {
                                scroll.ScrollToEnd();
                                window.UpdateLayout();
                                Assert.InRange(scroll.Offset.Y, scroll.Extent.Height - scroll.Viewport.Height - 1, scroll.Extent.Height);
                            }
                        }
                    }
                }
                home.ApplyLayout(HomePreset.Balance, HomeLayout.Default(HomePreset.Balance));
                ResizeHome(1600, 240);
                var scroller = home.FindControl<ScrollViewer>("HomeScroll")!;
                var requiredHeight = scroller.Extent.Height;
                var warmup = home.FindControl<HomeShelfView>("Warmup")!.FindControl<ItemsControl>("Cards")!;
                var originalMaps = warmup.ItemsSource;
                ResizeHome(1600, requiredHeight - 12);
                Assert.True(scroller.Extent.Height > scroller.Viewport.Height, $"Threshold {requiredHeight}, extent {scroller.Extent} / {scroller.Viewport}");
                scroller.ScrollToEnd();
                ResizeHome(1600, requiredHeight + 12);
                Assert.InRange(scroller.Extent.Height, 1, scroller.Viewport.Height + 1);
                Assert.Equal(0, scroller.Offset.Y);
                Assert.Same(originalMaps, warmup.ItemsSource);
                ResizeHome(1600, 240);
                home.ApplyLayout(HomePreset.Balance, new()
                {
                    Widget = false,
                    Replay = false,
                    Farm = false,
                    Pass = false,
                    Count = 1
                });
                window.UpdateLayout();
                Assert.InRange(scroller.Extent.Height, 1, scroller.Viewport.Height + 1);
                Assert.Equal(1, warmup.ItemCount);
                home.ApplyLayout(HomePreset.Balance, HomeLayout.Default(HomePreset.Balance));
                window.UpdateLayout();
                Assert.Equal(rc.Value, home.FindControl<TextBlock>("RcDan")!.Text);
                Assert.Equal(ln.Value, home.FindControl<TextBlock>("LnDan")!.Text);
                var chips = home.FindControl<ItemsControl>("ChartChips")!.Items.Cast<MapChip>().ToArray();
                Assert.Contains(chips, c => c.Label == "NC");
                Assert.Contains(chips, c => c.HintKey == "chip.main_displayed" && c.Label.Contains("Technical"));
                var metrics = home.FindControl<Grid>("ChartMetrics")!;
                var beforeLoading = metrics.Bounds;
                home.SetFrame(new(true, "tracker.loading", view with
                {
                    AnalysisPending = true,
                    Skills = [],
                    Ranks = [],
                    Difficulty = new()
                    {
                        Keys = 4,
                        ChartRate = 1
                    }
                }));
                window.UpdateLayout();
                Assert.True(home.FindControl<WrapPanel>("PendingChips")!.IsVisible);
                Assert.Equal(beforeLoading, metrics.Bounds);
                home.ShowMaps(null, null, "home.loading");
                window.UpdateLayout();
                var shelf = home.FindControl<HomeShelfView>("Warmup")!;
                Assert.Equal(3, shelf.FindControl<ItemsControl>("LoadingCards")!.ItemCount);
                Assert.False(shelf.FindControl<Button>("Dice")!.IsEnabled);
                home.ShowMaps(null, null, "home.catalog_error");
                Assert.False(shelf.FindControl<ItemsControl>("LoadingCards")!.IsVisible);
                Assert.True(shelf.FindControl<TextBlock>("Empty")!.IsVisible);
                foreach (var state in new[] { WindowState.Maximized, WindowState.Normal })
                {
                    window.WindowState = state;
                    window.UpdateLayout();
                    var close = caption.FindControl<Button>("Dismiss")!;
                    var corner = close.TranslatePoint(new Point(close.Bounds.Width, close.Bounds.Height), window)!.Value;
                    Assert.InRange(corner.X, close.Bounds.Width, window.Bounds.Width - (state == WindowState.Normal ? 5 : 0));
                    Assert.InRange(corner.Y, close.Bounds.Height, window.Bounds.Height);
                    Assert.Equal(state == WindowState.Normal, caption.FindControl<global::Avalonia.Controls.Shapes.Path>("MaxIcon")!.IsVisible);
                }
                home.SetFrame(new(true, "tracker.local_ready", view with
                {
                    Beatmap = view.Beatmap with
                    {
                        Id = "124",
                        Version = "Another"
                    }
                }));
                Assert.False(details.IsVisible);
                Assert.Equal(UiText.Get("home.no_attempt"), resultTitle.Text);
                Assert.False(home.FindControl<ReplayOffsetChart>("Timing")!.IsVisible);
                Assert.False(home.FindControl<Border>("TimingSkeleton")!.IsVisible);
                Assert.Empty(home.FindControl<ItemsControl>("ResultChips")!.Items);
                home.SetFrame(new(true, "tracker.local_ready", view, FileHash: hash));
                Assert.True(details.IsVisible);
                Assert.Equal(play.Replay.Title, resultTitle.Text);
                var accuracy = home.FindControl<TextBlock>("ResultAccuracy")!;
                var priorAccuracy = accuracy.Text;
                var next = play with
                {
                    CapturedAt = play.CapturedAt.AddMinutes(5),
                    Accuracy = .99
                };
                home.SetContext(context with
                {
                    Attempts = new HomeAttemptHistory([play, next], "Player", LocalLibrary.OsuMania)
                });
                Assert.NotEqual(priorAccuracy, accuracy.Text);
                home.SetContext(context with
                {
                    Player = "Other"
                });
                Assert.False(details.IsVisible);
                home.SetFrame(null);
                Assert.False(details.IsVisible);
                Assert.Equal(UiText.Get("home.select_for_attempt"), resultTitle.Text);
                Assert.Empty(home.FindControl<ItemsControl>("ChartChips")!.Items);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}

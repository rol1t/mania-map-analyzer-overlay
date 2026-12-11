using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class FarmAccuracyTests
{
    [Fact]
    public void MinimumPpUsesTheReachableBoundsAfterTheModFilter()
    {
        var data = new PracticeChartData(null, null, 17);
        var normal = new FarmVariant(1, 5, 1500, 0, "Reform 4 mid", null, 0, data);
        var chart = new CatalogChart(new("hash", "Song", 4, 5, 42, 90000, true), data with
        {
            Farm = [normal, normal with { Rate = 1.5, Stars = 6 }]
        });
        FarmSelection Find(double? rate, int minimumPp) => PracticeAdvisor.SelectFarmTarget(
            PracticeAdvisor.PrepareFarm([chart], null, 4, false, false, rate), minimumPp);

        var selection = Find(1, 200);
        Assert.Equal(200, selection.MinimumTargetPp);
        Assert.Equal(97m, Assert.Single(selection.Maps).PpAccuracy);

        var capped = Find(1, 2000);
        Assert.Equal(capped.Available!.Value.Maximum, capped.MinimumTargetPp);
        Assert.True(Find(null, 2000).MinimumTargetPp > capped.MinimumTargetPp);
        Assert.Null(Find(.75, 200).Best);
    }

    [Fact]
    public void MinimumPpFiltersWithoutChangingThePredictedTargets()
    {
        var data = new PracticeChartData(null, null, 17);
        var chart = new CatalogChart(new("hash", "Song", 4, 5, 42, 90000, true), data);
        var efficient = new PracticeSuggestion(chart, null, 0, Pp: 261.25, PpAccuracy: 99m);
        var best = new PracticeSuggestion(chart, null, 1, Pp: 270, PpAccuracy: 92m);
        var candidates = new FarmCandidates([efficient, best], new(261, 270), best);

        var broad = PracticeAdvisor.SelectFarmTarget(candidates, 250);
        Assert.Equal(new[] { best, efficient }, broad.Maps);
        Assert.Same(best, broad.Best);
        Assert.Equal(270, broad.Available!.Value.Maximum);

        var narrow = PracticeAdvisor.SelectFarmTarget(candidates, 265);
        Assert.Same(best, Assert.Single(narrow.Maps));
        Assert.Equal(broad.Available, narrow.Available);
        Assert.Equal(265, narrow.MinimumTargetPp);
    }

    [Fact]
    public void TargetAllowsASmallMsdHeadroomWithoutBoostingAccuracy()
    {
        CatalogChart Chart(int id, double stars, double msd)
        {
            var data = new PracticeChartData(Enumerable.Repeat(msd, 7).ToArray(), null, msd);
            var variant = new FarmVariant(1, stars, 1500, 0, "Reform 4 mid", null, 0, data);
            return new(new($"hash-{id}", $"Song {id}", 4, stars, id, 90000, true), data with
            {
                Farm = [variant]
            });
        }
        var ordinaryChart = Chart(1, 6, 17);
        var stretchChart = Chart(2, 7, 20.25);
        var outOfReach = Chart(3, 9, 20.75);
        var profile = new RatingProfile(18, Enumerable.Repeat(18f, 7).ToArray(), 4);
        var dans = new FarmPlayerDans(new()
        {
            NumericValue = 5,
            Value = "Reform 5"
        }, null);
        FarmSelection Select(bool onlyClearable, params CatalogChart[] maps) => PracticeAdvisor.SelectFarmTarget(
            PracticeAdvisor.PrepareFarm(maps, profile, 4, onlyClearable, false, 1, playerDans: dans), 1000);

        var ordinary = Select(true, ordinaryChart, stretchChart, outOfReach);
        var normalMap = Assert.Single(ordinary.Maps);
        var stretch = Select(false, ordinaryChart, stretchChart, outOfReach);
        var stretchMap = Assert.Single(stretch.Maps);
        Assert.False(normalMap.StretchScore);
        Assert.True(stretchMap.StretchScore);
        Assert.Equal(stretchChart, stretchMap.Entry);
        Assert.Equal(-2.25, stretchMap.Estimate!.Margin);
        Assert.Equal(95.31m, stretchMap.PpAccuracy);
        Assert.True(stretch.Available!.Value.Maximum > ordinary.Available!.Value.Maximum);
        Assert.Equal(stretch.Available.Value.Maximum, stretch.MinimumTargetPp);
        Assert.Equal(stretchMap, Select(false, stretchChart).Best);
        Assert.Null(Select(false, outOfReach).Best);
    }

    [Fact]
    public void CatalogFallbackChoosesTheModeWithTheMostPreparedFarmMaps()
    {
        var data = new PracticeChartData(null, null, 17);
        var farm = data with
        {
            Farm = [new(1, 5, 1500, 0, "7", null, 0, data)]
        };
        CatalogChart Chart(int id, int keys, PracticeChartData stats, bool awardsPp = true) =>
            new(new($"hash-{id}", $"Chart {id}", keys, 5, id, 90000, awardsPp), stats);
        Assert.Equal(7, PracticeAdvisor.DefaultFarmKeys([Chart(1, 4, farm), Chart(2, 4, data), Chart(3, 4, farm, false),
            Chart(4, 7, farm), Chart(5, 7, farm)]));
        Assert.Equal(4, PracticeAdvisor.DefaultFarmKeys([Chart(1, 7, data)]));
    }

    [Fact]
    public void TheDisplayedPpUsesInclusiveRangeBoundsAndTheSelectedMod()
    {
        var data = new PracticeChartData(null, null, 17);
        var normal = new FarmVariant(1, 5, 1500, 0, "Reform 4 mid", null, 0, data);
        var chart = new CatalogChart(new("hash", "Song", 4, 5, 42, 90000, true),
            data with
            {
                Farm = [normal, normal with { Rate = 1.5, Stars = 6 }]
            });
        FarmSelection Search(double? rate, PpRange range) =>
            PracticeAdvisor.FindFarm([chart], null, 4, false, false, range, rate);
        var nm = Search(1, new(1, null));
        var pp = PracticeAdvisor.DisplayPp(Assert.Single(nm.Maps).Pp!.Value);
        Assert.Equal(new PpRange(pp, pp), nm.Available);
        Assert.Single(Search(null, new(pp, pp)).Maps);
        Assert.Empty(Search(1, new(pp + 1, null)).Maps);
        Assert.Empty(Search(1, new(1, pp - 1)).Maps);
        Assert.Null(Search(.75, new(1, null)).Available);
        Assert.Empty(Search(1.5, new(pp, pp)).Maps);
    }

    [Theory]
    [InlineData(null, false, false, 9)]
    [InlineData(1d, false, false, 7)]
    [InlineData(.75, false, false, 5)]
    [InlineData(null, true, false, 7)]
    [InlineData(null, true, true, 5)]
    public void AvailablePpComesFromTheEstimatedAccuracyAfterActiveFilters(double? rate, bool clearable, bool excludeSv, int bestStars)
    {
        var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 4);
        var dans = new FarmPlayerDans(new()
        {
            NumericValue = 5
        }, null);
        CatalogChart Chart(string hash, double speed, int stars, string rc, string sv)
        {
            var data = new PracticeChartData(Enumerable.Repeat(16d, 7).ToArray(), null, 16, new(sv, 0, 1));
            var variant = new FarmVariant(speed, stars, 1500, 0, rc, null, 0, data);
            return new(new(hash, hash, 4, stars, 42, 90000, true), data with
            {
                Farm = [variant]
            });
        }
        CatalogChart[] charts = [Chart("ht", .75, 5, "Reform 5 mid", "none"), Chart("nm", 1, 7, "Reform 5 mid", "light"),
            Chart("dt", 1.5, 9, "Reform 6 mid", "none"), Chart("too hard", 1.5, 10, "Reform 7 mid", "none")];
        FarmSelection Search(PpRange range) =>
            PracticeAdvisor.FindFarm(charts, profile, 4, clearable, excludeSv, range, rate, playerDans: dans);
        var broad = Search(new(1, null));
        var expectedPp = 8 * Math.Pow(bestStars - .15, 2.2) * 1.1 * .975;
        var pp = PracticeAdvisor.DisplayPp(expectedPp);
        Assert.Equal(pp, broad.Available!.Value.Maximum);
        var best = Assert.Single(Search(new(pp, pp)).Maps);
        Assert.Equal(99.5m, best.PpAccuracy);
        Assert.Equal(expectedPp, best.Pp!.Value, 8);
        Assert.Empty(Search(new(pp + 1, null)).Maps);
    }

    [Fact]
    public void EachVariantKeepsItsOwnEstimatedAccuracyAsTheRangeChanges()
    {
        var baseline = new PracticeChartData(null, null, 20);
        var normal = new FarmVariant(1, 4, 1200, 0, "Reform 4 mid", null, 0, baseline);
        CatalogChart Chart(int id, params FarmVariant[] variants) =>
            new(new($"hash-{id}", $"Song {id}", 4, 5, id, 90000, true), baseline with
            {
                Farm = variants
            });
        var chart = Chart(4, normal with
        {
            Rate = .75,
            Stars = 4.5,
            Data = baseline with
            {
                Msd = 16
            }
        }, normal with
        {
            Rate = 1.5,
            Stars = 6.5,
            Data = baseline with
            {
                Msd = 24
            }
        });
        var attempts = Enumerable.Range(1, 3).Select(id => new PlayMsdHistory.PlayResult(18, .98, 1, "MinaCalc",
            DateTimeOffset.UnixEpoch.AddDays(id), Passed: true, Keys: 4,
            Replay: new(Guid.NewGuid(), $"hash-{id}", "", "", "Player", "NM", true, $"Song {id}", 0),
            Judgements: new(60, 40, 0, 0, 0, 0)));
        var history = new FarmAccuracyHistory(attempts);
        var catalog = new[] { Chart(1, normal), Chart(2, normal), Chart(3, normal), chart };
        FarmSelection Search(PpRange range, double? rate = null) =>
            PracticeAdvisor.FindFarm(catalog, null, 4, false, false, range, rate, accuracyHistory: history);

        var easy = Assert.Single(Search(new(100, null), .75).Maps);
        var hard = Assert.Single(Search(new(100, null), 1.5).Maps);
        Assert.Equal(99.5m, easy.PpAccuracy);
        Assert.Equal(94.5m, hard.PpAccuracy);
        var hardPp = PracticeAdvisor.DisplayPp(hard.Pp!.Value);
        var result = Assert.Single(Search(new(hardPp, hardPp)).Maps);
        Assert.Equal(hard.Variant, result.Variant);
        Assert.Equal(hard.PpAccuracy, result.PpAccuracy);
        Assert.Equal(hard.Pp, result.Pp);
        Assert.Empty(Search(new(hardPp + 1, null)).Maps);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PersonalDanLimitsEachRateBeforeSettingTheAvailablePpRange(bool onlyClearable)
    {
        var data = new PracticeChartData(Enumerable.Repeat(16d, 7).ToArray(), null, 16);
        var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 4);
        var dans = new FarmPlayerDans(new()
        {
            NumericValue = 5.2,
            Value = "Reform 5+"
        }, null);
        var halfTime = new FarmVariant(.75, 5, 1400, 0, "Reform 5 mid/high", null, 0, data);
        var normal = halfTime with
        {
            Rate = 1,
            Stars = 6,
            Rc = "Reform 6 mid/high"
        };
        var doubleTime = halfTime with
        {
            Rate = 1.5,
            Stars = 9,
            Rc = "Reform 6 high"
        };
        FarmSelection Search(params FarmVariant[] variants)
        {
            var chart = new CatalogChart(new("hash", "Song", 4, 6, 42, 90000, true), data with
            {
                Farm = variants
            });
            return PracticeAdvisor.FindFarm([chart], profile, 4, onlyClearable, false, new(100, null), null, playerDans: dans);
        }

        var selection = Search(doubleTime, normal, halfTime);
        var limit = Search(onlyClearable ? halfTime : normal);
        Assert.Equal(limit.Available!.Value.Maximum, selection.Available!.Value.Maximum);
        Assert.Equal(onlyClearable ? 1 : 2, selection.Maps.Length);
        Assert.Equal(halfTime, selection.Maps[0].Variant);
        Assert.Equal("clearable", selection.Maps[0].Tier);
        if (!onlyClearable)
        {
            Assert.Equal(normal, selection.Maps[1].Variant);
            Assert.Equal("passable", selection.Maps[1].Tier);
            Assert.Equal(-1, selection.Maps[1].Dan!.Margin);
        }
        Assert.Empty(Search(halfTime with
        {
            Data = data with
            {
                Skills = Enumerable.Repeat(23d, 7).ToArray()
            }
        }).Maps);
    }

    [Theory]
    [InlineData(.14, 5, null, true)]
    [InlineData(.15, 5, null, false)]
    [InlineData(.5, 9, 3, false)]
    [InlineData(.5, 3, 9, false)]
    [InlineData(.5, 6, 4, true)]
    [InlineData(.85, null, 5, false)]
    [InlineData(.86, null, 5, true)]
    public void MixedChartsMustBeReachableOnEachRelevantLadder(double holdRatio, int? rc, int? ln, bool reachable)
    {
        var data = new PracticeChartData(null, null, 17);
        var variant = new FarmVariant(1, 5, 1000, (int)(1000 * holdRatio), "Reform 5 mid", "LN 5 mid", holdRatio, data);
        var chart = new CatalogChart(new("hash", "Song", 4, 5, 42, 90000, true), data with
        {
            Farm = [variant]
        });
        var dans = new FarmPlayerDans(rc.HasValue ? new()
        {
            NumericValue = rc,
            Value = $"Reform {rc}"
        } : null,
            ln.HasValue ? new()
            {
                NumericValue = ln,
                Value = $"LN {ln}"
            } : null);
        var maps = PracticeAdvisor.FindFarm([chart], null, 4, false, false, new(100, null), 1, playerDans: dans).Maps;
        if (reachable)
        {
            var match = Assert.Single(maps).Dan!;
            Assert.Equal(holdRatio < .15 ? variant.Rc : variant.Ln, match.Chart);
        }
        else
        {
            Assert.Empty(maps);
        }
    }

    [Fact]
    public void AnUnratedPlayerCanBrowseButDoesNotGetAPersonalClearPrediction()
    {
        var data = new PracticeChartData(Enumerable.Repeat(16d, 7).ToArray(), null, 16);
        var variant = new FarmVariant(1, 5, 1400, 0, "Reform 5 mid", null, 0, data);
        var chart = new CatalogChart(new("hash", "Song", 4, 5, 42, 90000, true), data with
        {
            Farm = [variant]
        });
        var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 4);
        var map = Assert.Single(PracticeAdvisor.FindFarm([chart], profile, 4, false, false, new(100, null), 1).Maps);
        Assert.Null(map.Dan);
        Assert.Null(map.Tier);
        Assert.Empty(PracticeAdvisor.FindFarm([chart], profile, 4, true, false, new(100, null), 1).Maps);
    }

    [Theory]
    [InlineData("lazer", .94, .96, true)]
    [InlineData("stable", .95999, null, false)]
    [InlineData("stable", .96, null, true)]
    [InlineData("etterna", .93, null, true)]
    [InlineData("etterna", .92999, null, false)]
    public void ClearUsesTheAccuracyOfTheCorrectClient(string source, double reported, double? classic, bool expected)
    {
        var play = new PlayMsdHistory.PlayResult(17, reported, 1, "test", DateTimeOffset.UtcNow, Passed: true,
            Replay: new(Guid.NewGuid(), "map", "", "v", "Me", "NM", true, "Map", 0, source), Keys: 4, StableAccuracy: classic);
        Assert.Equal(expected, PracticeAdvisor.ClearedAtNormalRate(new("Map", [play], 17)));
        Assert.False(PracticeAdvisor.ClearedAtNormalRate(new("Map", [play with { Rate = 1.5 }], 17)));
        var map = new TosuBeatmapSnapshot(new("1", "hash"), "osu file format v14", new(), 1, [], DateTimeOffset.UtcNow)
        {
            FinalJudgements = new(0, 96, 0, 0, 0, 4)
        };
        Assert.Equal(.96, PlayMsdHistory.StableAccuracy(map));
    }
}

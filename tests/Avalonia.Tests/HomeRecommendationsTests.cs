using System.Text.Json;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class HomeRecommendationsTests
{
    [Fact]
    public void LatestAttemptUsesTheSelectedDifficultyAndPlayerAcrossOsuClientsAndMods()
    {
        var stamp = new ReplayStamp(Guid.NewGuid(), "file-sha", "", "", "Player", "NM", true, "Song", 100);
        var first = new PlayMsdHistory.PlayResult(15, .97, 1, "MinaCalc", DateTimeOffset.UnixEpoch, Replay: stamp, Chart: "osu-123", Keys: 4);
        var stable = first with
        {
            CapturedAt = first.CapturedAt.AddMinutes(1),
            Rate = 1.5,
            Chart = "stable-123",
            Replay = stamp with
            {
                ChartHash = "checksum",
                Mods = "DT",
                Source = "stable"
            }
        };
        var otherDifficulty = stable with
        {
            CapturedAt = stable.CapturedAt.AddMinutes(1),
            Chart = "osu-456",
            Replay = stamp with
            {
                ChartHash = "different-file"
            }
        };
        var otherPlayer = first with
        {
            CapturedAt = stable.CapturedAt.AddDays(1),
            Replay = stamp with
            {
                Player = "Other"
            }
        };
        var history = new HomeAttemptHistory([stable, otherDifficulty, otherPlayer, first], "PLAYER", LocalLibrary.OsuMania);
        var frame = Selected("123", "lazer") with
        {
            FileHash = stamp.ChartHash
        };
        Assert.Same(stable, history.LatestFor(frame, "Player"));
        Assert.Same(otherDifficulty, history.LatestFor(Selected("456", "stable"), "player"));
        Assert.Null(history.LatestFor(Selected("789", "lazer"), "Player"));
        Assert.Null(history.LatestFor(frame, "Other"));
        Assert.Null(history.LatestFor(frame with
        {
            Connected = false
        }, "Player"));
        Assert.Null(history.LatestFor(null, "Player"));
    }

    [Fact]
    public void LocalAndOlderScoresMatchByLocalIdOrFileIdentityWithinTheirLibrary()
    {
        var stamp = new ReplayStamp(Guid.NewGuid(), "storage-hash", "", "", "Player", "", true, "Song", 0);
        var local = new PlayMsdHistory.PlayResult(16, .96, 1, "", DateTimeOffset.UnixEpoch, Replay: stamp, Chart: "osu-local-ABC");
        var stable = local with
        {
            Chart = null,
            Replay = stamp with
            {
                Source = "stable",
                ChartHash = "md5"
            }
        };
        var etterna = local with
        {
            Chart = "etterna-digest",
            Replay = stamp with
            {
                Source = "etterna",
                ChartHash = "XchartKey"
            }
        };
        var osu = new HomeAttemptHistory([etterna, local, stable], "Player", LocalLibrary.OsuMania);
        Assert.Same(local, osu.LatestFor(Selected("local-abc", "stable"), "Player"));
        Assert.Same(local, osu.LatestFor(Selected("md5-of-local", "lazer") with
        {
            FileHash = "storage-hash"
        }, "Player"));
        Assert.Same(stable, osu.LatestFor(Selected("md5", "lazer") with
        {
            BeatmapChecksum = "MD5"
        }, "Player"));
        var native = new HomeAttemptHistory([stable, etterna], "Player", LocalLibrary.Etterna);
        Assert.Same(etterna, native.LatestFor(Selected("etterna-XchartKey", "etterna"), "Player"));
        Assert.Null(native.LatestFor(Selected("etterna-other", "etterna"), "Player"));
        Assert.Null(native.LatestFor(Selected("etterna-XchartKey", "stable"), "Player"));
    }

    private static LocalGameFrame Selected(string id, string client) => new(true, "tracker.local_ready",
        new OverlayViewState { GameClient = client, Beatmap = new() { Id = id, Title = "Song" } });

    private static PracticeSuggestion Map(int id, double msd = 16)
    {
        var chart = new CatalogChart(new($"hash-{id}", $"Song {id}", 4, 5, id, 90000, true),
            new(Enumerable.Repeat(msd, 7).ToArray(), null, msd, new("none", 0, 1)));
        return new(chart, null, id);
    }

    [Fact]
    public void RollsOnlyOneShelfAndExhaustsUnseenChartsBeforeRepeating()
    {
        var options = Enumerable.Range(1, 7).Select(id => Map(id)).ToArray();
        var shelf = new HomeShelfSelection();
        var other = new HomeShelfSelection();
        shelf.Update(options.Concat(options), 3);
        other.Update(options, 3);
        var first = shelf.Visible.ToArray();
        var seen = first.ToHashSet();
        for (var i = 0; i < 2; i++)
        {
            var previous = shelf.Visible;
            shelf.Roll();
            Assert.Empty(previous.Intersect(shelf.Visible));
            seen.UnionWith(shelf.Visible);
            // Reopening Home after inspecting the practice category preserves the draw.
            var draw = shelf.Visible.ToArray();
            shelf.Update(options, 3);
            Assert.Equal(draw, shelf.Visible);
        }
        Assert.Equal(7, seen.Count);
        Assert.Equal(first, other.Visible);
        shelf.Update(options[..2], 3);
        Assert.Equal(2, shelf.Visible.Count);
        Assert.False(shelf.CanRoll);
        shelf.Update([], 3);
        Assert.Empty(shelf.Visible);
        Assert.False(shelf.CanRoll);
    }

    [Fact]
    public void HomeAndPracticeAgreeOnEligibleMapsAndPpFilters()
    {
        var warm = Map(1).Entry;
        var stretch = Map(2, 21).Entry;
        var normal = new FarmVariant(1, 5, 1500, 0, "Reform 4 mid", null, 0, warm.Data);
        var ranked = warm with
        {
            Data = warm.Data with
            {
                Farm = [normal, normal with { Rate = 1.5, Stars = 6 }]
            }
        };
        CatalogChart[] entries = [ranked, stretch];
        var catalog = new HomeCatalog();
        ((IProgress<PracticeSearchResult>)catalog).Report(new(2, 2, 0, entries));
        var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 5);
        var report = new LocalProgressReport([], [], 5, [new(new DateOnly(2026, 1, 1), profile)], false, null, null);
        var context = new HomePracticeContext(report, "Player", 4, new HashSet<string>(), false, true, new(200, 1000), 1.5);
        var actual = catalog.Recommend(context, LocalLibrary.OsuMania);
        Assert.Equal(ranked, Assert.Single(actual.Warmup).Entry);
        Assert.Equal(stretch, Assert.Single(actual.Pass).Entry);
        var full = PracticeAdvisor.FindFarm(entries, profile, 4, false, true, context.FarmRange, 1.5);
        Assert.Equal(full.Maps, actual.Farm!.Maps);
        Assert.Equal(1.5, Assert.Single(actual.Farm.Maps).Variant!.Rate);
        var native = catalog.Recommend(context with
        {
            Cleared = new HashSet<string> { stretch.Chart.Hash }
        }, LocalLibrary.Etterna);
        Assert.Null(native.Farm);
        Assert.Empty(native.Pass);
        Assert.Empty(catalog.Recommend(context with
        {
            Keys = 7
        }, LocalLibrary.OsuMania).Warmup);
    }

    [Fact]
    public void OlderSettingsOpenBalanceAndPresetsRoundTripIndependently()
    {
        var old = JsonSerializer.Deserialize<LauncherSettings>("{}")!;
        Assert.Equal(HomePreset.Balance, old.HomePreset);
        Assert.Equal(3, old.CurrentHomeLayout().Count);
        old.HomeLayouts["Balance"] = new()
        {
            Replay = false,
            Count = 2,
            Accent = "sage"
        };
        old.HomePreset = HomePreset.Discover;
        var restored = JsonSerializer.Deserialize<LauncherSettings>(JsonSerializer.Serialize(old))!;
        Assert.True(restored.CurrentHomeLayout().MapsFirst);
        Assert.True(restored.CurrentHomeLayout().Replay);
        restored.HomePreset = HomePreset.Balance;
        Assert.Equal(old.HomeLayouts["Balance"], restored.CurrentHomeLayout());
        restored.Clone().HomeLayouts.Clear();
        Assert.Single(restored.HomeLayouts);
    }
}

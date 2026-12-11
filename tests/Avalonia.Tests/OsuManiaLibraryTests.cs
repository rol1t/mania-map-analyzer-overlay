using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class OsuManiaLibraryTests
{
    [Theory]
    [InlineData("Lazer")]
    [InlineData("Stable")]
    [InlineData("OsuMania")]
    public void BothOsuSettingsOpenTheCombinedLibrary(string saved)
    {
        var library = LocalGames.LibraryFromSetting(saved);
        Assert.Equal(LocalLibrary.OsuMania, library);
        Assert.True(library.Includes(null));
        Assert.True(library.Includes("lazer"));
        Assert.True(library.Includes("stable"));
        Assert.False(library.Includes("etterna"));
        Assert.Equal(LocalLibrary.Etterna, LocalGames.LibraryFromSetting("Etterna"));
    }

    [Fact]
    public void SameDifficultyAcrossClientsHasOneRatingAndTwoLabelledAttempts()
    {
        Play Score(string source, string hash, string chart, int hour, string? checksum = null) =>
            new(14, 0.97, 1, "test", DateTimeOffset.UnixEpoch.AddHours(hour), Passed: true,
                Replay: new ReplayStamp(Guid.NewGuid(), hash, "", "v", "Player", "NM", true, "Map", 10, source) { BeatmapMd5 = checksum },
                Chart: chart, Keys: 4, Profile: new(0.97, 14, Enumerable.Repeat(14d, 7).ToArray()));
        var md5 = new string('a', 32);
        Play[] archive = [Score("lazer", new string('b', 64), "osu-123", 2, md5), Score("stable", md5, "stable-123", 1),
            Score("etterna", "other", "etterna-abc", 0)];
        var report = LocalProgressReport.Build(archive.Where(p => LocalLibrary.OsuMania.Includes(p.Replay!.Source)),
            "player", 4, TimeZoneInfo.Utc, "v");
        Assert.Equal(2, report.Attempts);
        Assert.Equal(1, report.RatingCharts);
        Assert.Equal(new[] { "lazer", "stable" }, Assert.Single(report.Charts).Attempts.Select(p => p.Replay!.Source));
    }

    [Fact]
    public void DifferentRevisionsWithTheSameOnlineIdKeepSeparateHistoryCards()
    {
        Play Score(string source, string hash, string prefix) =>
            new(14, .97, 1, "test", DateTimeOffset.UnixEpoch, Passed: true,
                Replay: new(Guid.NewGuid(), hash, "", "v", "Player", "NM", true, "Map", 10, source),
                Chart: prefix + "-123", Keys: 4);
        Play[] archive = [Score("lazer", new string('a', 64), "osu"), Score("stable", new string('b', 32), "stable")];

        var report = LocalProgressReport.Build(archive, "player", 4, TimeZoneInfo.Utc, "v");

        Assert.Equal(2, report.Charts.Count);
        Assert.All(report.Charts, chart => Assert.Single(chart.Attempts));
    }
}

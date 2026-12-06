using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ExternalChartRatingsTests
{
    [Fact]
    public async Task EtternaSelectionSuppliesChartDifficultyAndRateUntilGameExits()
    {
        await using var source = new EtternaBeatmapSource(new MissingTosuSource());
        using var song = JsonDocument.Parse("""
            { "type": "song", "payload": { "source": "etterna", "rawText": "#NOTEDATA:;",
              "meta": { "title": "Song", "difficulty": "Challenge" }, "modData": { "speedRate": "1.3" } } }
            """);
        source.ApplyFrame(song.RootElement);

        var chart = await source.GetCurrentAsync();
        Assert.StartsWith("etterna-", chart.Identity.Id, StringComparison.Ordinal);
        Assert.Equal("Challenge", chart.EtternaDifficulty);
        Assert.Equal("#NOTEDATA:;", chart.RawBeatmap);
        Assert.Equal(1.3, chart.Rate);
        var result = EtternaBeatmapSource.ApplyResult(chart, ["Song", "", "Challenge", "1.3", "0.971", "22.48"]);
        Assert.Equal(0.971, result.FinalAccuracy);
        Assert.Equal(22.48, result.FinalMsd);
        Assert.Same(chart, EtternaBeatmapSource.ApplyResult(chart, ["Song", "", "Challenge", "1.0", "0.971", "22.48"]));

        using var state = JsonDocument.Parse("""
            { "type": "state", "payload": { "sources": { "etterna": { "alive": false } } } }
            """);
        source.ApplyFrame(state.RootElement);
        Assert.Null(source.ReadGameplay());
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetCurrentAsync());
    }

    [Fact]
    public void TrackerReadsTheExactRateAndPrimaryLadder()
    {
        using var response = JsonDocument.Parse("""
            { "msd": { "Overall": 17.5 }, "rates": [
                { "rate": 1.2, "msd": { "Overall": 22.04, "Technical": 19.2 },
                  "dan": { "family": "ln", "label": "10+", "value": 10.27 },
                  "secondaryDan": { "family": "rc", "label": "7", "value": 7.01 } }
            ] }
            """);
        Assert.Null(ManiaTrackerChartRatings.ParseRating(response.RootElement, 1.5));
        var rating = Assert.IsType<ManiaTrackerChartRatings.Rating>(
            ManiaTrackerChartRatings.ParseRating(response.RootElement, 1.2));

        Assert.Equal(22.04, rating.Skills.Single(skill => skill.Id == "skills.overall").Value);
        var primary = Assert.Single(rating.Ranks, rank => rank.IsPrimary);
        Assert.Equal("ln-dan", primary.SystemId);
        Assert.Equal("10+", primary.Value);
    }

    private sealed class MissingTosuSource : ITosuBeatmapSource
    {
        public Task<TosuBeatmapSnapshot> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<TosuBeatmapSnapshot>(new InvalidOperationException());
    }
}

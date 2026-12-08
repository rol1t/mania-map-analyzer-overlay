using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ExternalChartRatingsTests
{
    [Fact]
    public async Task EtternaImportsFinishedPlaysAfterLeavingEvaluationAndSwitchingRate()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var save = root.CreateSubdirectory("Save");
            await using var source = new EtternaBeatmapSource(new MissingTosuSource(), root.FullName);
            using var song = JsonDocument.Parse("""
                { "type": "song", "payload": { "source": "etterna", "rawText": "#NOTES:;",
                  "meta": { "title": "Song", "artist": "Artist", "difficulty": "Challenge", "version": "Challenge 10" },
                  "modData": { "speedRate": "0.95" } } }
                """);
            source.ApplyFrame(song.RootElement);
            var key = source.Current!.EtternaResultKey!;
            string Pending(string id) => Path.Combine(save.FullName, $"ManiaOverlayPending-{id}.txt");
            void Write(string id, string rating, DateTime time)
            {
                File.WriteAllLines(Pending(id), ["Song", "Artist", "Challenge", "1.3", "0.97", rating, key, id]);
                File.SetLastWriteTimeUtc(Pending(id), time);
            }
            var now = DateTime.UtcNow.AddHours(-1);
            Write("S002", "22.4", now);
            Write("S001", "21", now.AddMinutes(-2));
            using var exit = JsonDocument.Parse("""{"type":"state","payload":{"sources":{"etterna":{"alive":false}}}}""");
            source.ApplyFrame(exit.RootElement);
            await Assert.ThrowsAsync<InvalidOperationException>(() => source.GetCurrentAsync()); // no active game
            Assert.Empty(save.GetFiles("ManiaOverlayPending-*.txt"));

            source.ApplyFrame(song.RootElement);
            var chart = await source.GetCurrentAsync();
            Assert.Equal(22.4, chart.FinalMsd);
            Assert.Equal(1.3, chart.FinalRate);
            Assert.Equal(0.95, chart.Rate);
            Assert.Equal(now, chart.FinalPlayedAt?.UtcDateTime);
            Assert.Equal("SongSelect", source.ReadGameplay()!.Value.GetProperty("state").GetProperty("name").GetString());
        }
        finally
        {
            root.Delete(true);
        }
    }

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

    [Fact]
    public void SevenKeyTrackerUsesPublishedAxesAtTheRequestedRate()
    {
        using var response = JsonDocument.Parse("""
            { "keyCount": 7, "msd": { "Overall": 20, "Jumpstream": 19, "Handstream": 17, "Chordjack": 18,
                "Speed": 14, "Technical": 15, "Stream": 12, "JackSpeed": 13, "ChordjackOnly": 10, "LN": 0 },
              "rates": [{ "rate": 1.2, "msd": { "Overall": 24, "Bracket": 23, "Handstream": 8, "LN": 26 } }] }
            """);
        var baseRate = ManiaTrackerChartRatings.ParseRating(response.RootElement, 1)!.Skills;
        Assert.Equal(new[] { "Overall", "Chordstream", "Bracket", "Jack", "Technical", "Delay" }, baseRate.Select(skill => skill.Label));
        Assert.Equal(new double?[] { 20, 19, 17, 18, 15, 14 }, baseRate.Select(skill => skill.Value));

        var faster = ManiaTrackerChartRatings.ParseRating(response.RootElement, 1.2)!.Skills;
        Assert.Equal(new[] { "skills.overall", "skills.bracket", "skills.ln" }, faster.Select(skill => skill.Id));
        Assert.Equal(new double?[] { 24, 23, 26 }, faster.Select(skill => skill.Value));
    }

    [Fact]
    public async Task SevenKeyLegacyCacheUpgradesAxesOffline()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var clock = TimeProvider.System;
            var entry = new
            {
                ExpiresAt = clock.GetUtcNow().AddDays(1),
                Result = new
                {
                    Keys = 7,
                    StatusKey = "tracker.ready",
                    Rating = new
                    {
                        Skills = new[]
                        {
                            new { Id = "skills.overall", Label = "Overall", Value = 24 },
                            new { Id = "skills.chordjack", Label = "Chordjack", Value = 23 },
                            new { Id = "skills.jackspeed", Label = "JackSpeed", Value = 14 }
                        },
                        Ranks = Array.Empty<object>()
                    }
                }
            };
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "123-1.json"), JsonSerializer.Serialize(entry));
            using var ratings = new ManiaTrackerChartRatings(new System.Net.Http.HttpClientHandler(), null, directory.FullName, clock);
            var result = await ratings.GetChartAsync(123, 1, default);
            Assert.Equal("tracker.cached", result.StatusKey);
            Assert.Equal(new[] { "skills.overall", "skills.jack" }, result.Rating!.Skills.Select(skill => skill.Id));
            Assert.Equal(23, result.Rating.Skills[1].Value);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class MissingTosuSource : ITosuBeatmapSource
    {
        public Task<TosuBeatmapSnapshot> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<TosuBeatmapSnapshot>(new InvalidOperationException());
    }
}

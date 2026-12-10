using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ExternalChartRatingsTests
{
    [Fact]
    public void NativeVibroRequiresSustainedRepeatsAtThePlayedRate()
    {
        var rows = new byte[160 * 8];
        for (var i = 0; i < 160; i++)
        {
            BitConverter.TryWriteBytes(rows.AsSpan(i * 8), 3u);
            BitConverter.TryWriteBytes(rows.AsSpan(i * 8 + 4), i * 0.038f);
        }
        Assert.True(EtternaLibrary.DominatedByFastRepeats(rows, 4, 1));
        Assert.False(EtternaLibrary.DominatedByFastRepeats(rows, 4, 0.5));
        Assert.False(EtternaLibrary.DominatedByFastRepeats(rows[..160], 4, 1));
        for (var i = 0; i < 160; i += 2)
        {
            BitConverter.TryWriteBytes(rows.AsSpan(i * 8), 12u);
        }
        Assert.False(EtternaLibrary.DominatedByFastRepeats(rows, 4, 1));
    }

    [Fact]
    public async Task EtternaImportsFinishedPlaysAfterLeavingEvaluationAndSwitchingRate()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var save = root.CreateSubdirectory("Save");
            await using var source = new EtternaBeatmapSource(root.FullName);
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
        await using var source = new EtternaBeatmapSource();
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
}

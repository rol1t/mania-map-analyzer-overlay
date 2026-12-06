using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class TosuPlayAccuracyTests
{
    [Fact]
    public void KeepsOnlyTheCompletedAttemptAndRejectsOtherCharts()
    {
        var collector = new TosuRealtimeCollector();
        var recorder = new TosuPlayAccuracy();
        var now = DateTimeOffset.UtcNow;
        Observe("playing", 4000, 30, 83, 0);
        Observe("playing", 5900, 42, 84, 2);
        Observe("playing", 500, 1, 100, 3);
        Observe("playing", 1550, 8, 98, 4);
        Observe("playing", 1750, 12, 97, 5);
        Observe("results", 1750, 12, 97, 6);

        var points = recorder.ReadResult(new BeatmapIdentity("101", "chart-a"), now.AddMinutes(3));
        Assert.Equal([500, 1550, 1750], points.Select(point => point.TimeMs));
        Assert.Equal(0.97, points[^1].Accuracy, 8);
        Assert.Empty(recorder.ReadResult(new BeatmapIdentity("101", "chart-b"), now.AddSeconds(6)));

        Observe("songSelect", 0, 0, 0, 7);
        Assert.Empty(recorder.ReadResult(new BeatmapIdentity("101", "chart-a"), now.AddSeconds(7)));

        void Observe(string state, int time, int hits, int accuracy, int seconds)
        {
            using var json = JsonDocument.Parse(FormattableString.Invariant($$"""
                { "state": { "name": "{{state}}" }, "beatmap": { "id": 101, "md5": "chart-a", "time": { "live": {{time}} } },
                  "play": { "score": {{hits * 1000}}, "accuracy": {{accuracy}}, "hits": { "300": {{hits}} } } }
                """));
            recorder.Observe(collector.Process(json.RootElement, receivedAt: now.AddSeconds(seconds))!);
        }
    }
}

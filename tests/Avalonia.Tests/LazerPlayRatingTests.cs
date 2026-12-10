using System.Net;
using System.Net.Http;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LazerPlayRatingTests
{
    private static readonly DateTimeOffset _start = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);
    private static readonly LazerSelection _map = new(new BeatmapSnapshot { Id = "123" }, 123, 1.2, 5, true, ModKey: "DT");

    [Fact]
    public void KeepsThePlayedMapWhenSelectionChangesAndIgnoresDisconnects()
    {
        var observer = new LazerPlayObserver();
        Assert.Null(observer.Observe(new(true, _map, true), _start));
        var next = _map with
        {
            OnlineId = 456
        };
        var play = Assert.IsType<LazerCompletedPlay>(observer.Observe(new(true, next, false), _start.AddMinutes(2)));
        Assert.Equal(123, play.Map.OnlineId);
        Assert.Equal(_start, play.StartedAt);
        Assert.Null(observer.Observe(new(true, next, true), _start.AddMinutes(3)));
        Assert.Null(observer.Observe(new(false, null, false), _start.AddMinutes(4)));
    }

    [Fact]
    public void UsesReplayTimingOnlyWhenJudgementsMatch()
    {
        var chart = OsuBeatmapParser.Parse("[Difficulty]\nCircleSize:4\n[HitObjects]\n64,192,1000,1,0\n192,192,1500,1,0\n", "chart");
        var frames = new[] { new ReplayInputEvent(1005, 0, ReplayInputKind.Press, 0, 1),
            new ReplayInputEvent(1525, 1, ReplayInputKind.Press, 1, 2) };
        var timing = Assert.IsType<ReplayTiming>(LazerPlayRating.RecoverRiceTiming(chart, frames, new(1, 1, 0, 0, 0, 0), 8, 1));
        Assert.Equal(new double?[] { 5, 25 }, timing.Offsets);
        Assert.Equal(2, timing.Accuracy.Length);
        Assert.Null(LazerPlayRating.RecoverRiceTiming(chart, frames, new(2, 0, 0, 0, 0, 0), 8, 1));
    }

    [Fact]
    public async Task FindsLazerReplayInRelocatedStorageForTheCurrentAttempt()
    {
        const string checksum = "0123456789abcdef0123456789abcdef";
        var root = Directory.CreateTempSubdirectory("lazer-local-replay-");
        try
        {
            var moved = root.CreateSubdirectory("lazer-files=custom");
            var files = moved.CreateSubdirectory(Path.Combine("files", "a", "ab"));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "storage.ini"), $"FullPath = {moved.FullName}\n");
            Assert.Equal(Path.Combine(moved.FullName, "files"), LazerLocalReplays.ResolveFilesDirectory(root.FullName));

            using var replays = new LazerLocalReplays(root.FullName);
            var endedAt = DateTimeOffset.UtcNow;
            var startedAt = endedAt.AddMinutes(-1);
            var filename = "ab" + new string('1', 62);
            await File.WriteAllBytesAsync(Path.Combine(files.FullName, filename), CreateReplay(checksum, endedAt));
            var old = "ab" + new string('2', 62);
            await File.WriteAllBytesAsync(Path.Combine(files.FullName, old), CreateReplay(checksum, startedAt.AddMinutes(-1)));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            List<StableOsrReplay> found = [];
            while (found.Count == 0)
            {
                await foreach (var replay in replays.ReadCandidatesAsync(checksum.ToUpperInvariant(), startedAt, endedAt, timeout.Token))
                {
                    found.Add(replay);
                }
                if (found.Count == 0)
                {
                    await Task.Delay(50, timeout.Token);
                }
            }

            Assert.Equal(endedAt, Assert.Single(found).Metadata.PlayedAt);
            Assert.Equal(2, found[0].InputEvents.Length);
            Assert.Null(await LazerLocalReplays.ReadReplayAsync(Path.Combine(files.FullName, filename), new string('f', 32), timeout.Token));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static byte[] CreateReplay(string checksum, DateTimeOffset date)
    {
        var frames = Convert.FromBase64String("XQAAgAApAAAAAAAAAAAYHx8EWDEQ8Pf9oJawXvFM8JgPImnhTmGc+f//kp4AAA==");
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write((byte)3);
        writer.Write(30_000_019);
        writer.Write((byte)0x0B);
        writer.Write(checksum);
        writer.Write(new byte[2 + 12 + 4 + 2 + 1 + 4 + 1]);
        writer.Write(date.UtcTicks);
        writer.Write(frames.Length);
        writer.Write(frames);
        writer.Write(0L);
        return data.ToArray();
    }

}

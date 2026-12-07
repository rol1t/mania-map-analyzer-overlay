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
    public void MatchesSubmittedScoreByAttemptAndRate()
    {
        using var scores = JsonDocument.Parse("""
            [
              {"id":13,"user_id":99,"ruleset_id":3,"beatmap_id":123,"passed":true,"ended_at":"2026-12-07T14:02:00Z",
               "mods":[{"acronym":"DT"}],"accuracy":0.98,"statistics":{"perfect":300}},
              {"id":12,"user_id":99,"ruleset_id":3,"beatmap_id":123,"passed":true,"ended_at":"2026-12-07T14:01:59Z",
               "mods":[{"acronym":"DT","settings":{"speed_change":1.2}}],"accuracy":0.95,"statistics":{"perfect":280,"great":20},"has_replay":true},
              {"id":11,"user_id":99,"ruleset_id":3,"beatmap_id":123,"passed":true,"ended_at":"2026-12-07T13:48:00Z",
               "mods":[{"acronym":"DT","settings":{"speed_change":1.2}}],"accuracy":0.98,"statistics":{"perfect":300}}
            ]
            """);
        var attempt = new LazerCompletedPlay(_map, _start, _start.AddMinutes(2));
        var matched = Assert.IsType<OsuSubmittedScore>(OsuSubmittedScoreClient.FindMatchingScore(scores.RootElement, 99, attempt, new HashSet<long>()));
        Assert.Equal(12L, matched.Id);
        Assert.True(matched.HasReplay);
        Assert.Equal(300, matched.Judgements.Total);
        Assert.Null(OsuSubmittedScoreClient.FindMatchingScore(scores.RootElement, 99, attempt, new HashSet<long> { 12 }));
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

    [Theory]
    [InlineData(HttpStatusCode.NotFound, 2)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    public async Task RetriesAReplayThatIsNotUploadedYetButStopsWhenAccessIsDenied(HttpStatusCode firstStatus, int expectedRequests)
    {
        using var handler = new ReplayHandler(firstStatus);
        using var client = new OsuSubmittedScoreClient(handler, new OsuScoreCredentials(1, 2, "test"));

        var bytes = await client.GetReplayAsync(123, CancellationToken.None);

        Assert.Equal(expectedRequests, handler.Downloads);
        if (firstStatus == HttpStatusCode.Forbidden)
        {
            Assert.Null(bytes);
        }
        else
        {
            Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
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

    private sealed class ReplayHandler(HttpStatusCode firstStatus) : HttpMessageHandler
    {
        public int Downloads
        {
            get; private set;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath == "/oauth/token")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"access_token":"test-token","expires_in":3600}""")
                });
            }

            Assert.Equal("/api/v2/scores/123/download", request.RequestUri?.AbsolutePath);
            var status = ++Downloads == 1 ? firstStatus : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent([1, 2, 3]) });
        }
    }
}

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ManiaTrackerModeTests
{
    [Fact]
    public void StartsLazerWithTheSelectedLocalSocketPort()
    {
        var executable = Path.Combine(Path.GetTempPath(), "osu lazer", "osu!.exe");
        var start = LazerLauncher.CreateStartInfo(executable, 49901);

        Assert.Equal(executable, start.FileName);
        Assert.Equal(Path.GetDirectoryName(executable), start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Equal("1", start.Environment["OSU_WEBSOCKET_SERVER"]);
        Assert.Equal("49901", start.Environment[LazerBeatmapFeed.PortVariable]);
        Assert.DoesNotContain("MANIA_TRACKER_KEY", start.Environment.Keys);
    }

    [Fact]
    public void FindsRenamedMacAppAndUsesItsDeclaredExecutable()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // The desktop app already loads Foundation through Avalonia's native host.
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var bundle = Path.Combine(directory.FullName, "Renamed lazer.app");
            var contents = Path.Combine(bundle, "Contents");
            var macOS = Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
            var executable = Path.Combine(macOS.FullName, "lazer-launcher");
            File.Copy("/usr/bin/true", executable);
            File.WriteAllText(Path.Combine(contents, "Info.plist"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0"><dict>
                    <key>CFBundleIdentifier</key><string>sh.ppy.osu.lazer</string>
                    <key>CFBundlePackageType</key><string>APPL</string>
                    <key>CFBundleExecutable</key><string>lazer-launcher</string>
                </dict></plist>
                """);

            Assert.Equal(executable, MacLazerApplication.FindInDirectory(directory.FullName));
            Assert.Equal(executable, LazerLauncher.FindExecutable(executable));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(" mt_example-123\r\n", "mt_example-123")]
    [InlineData("mt_", null)]
    [InlineData("Bearer mt_example", null)]
    [InlineData("mt_first\nmt_second", null)]
    [InlineData(null, null)]
    public void AcceptsOnlyCopiedManiaTrackerKeys(string? input, string? expected) =>
        Assert.Equal(expected, ManiaTrackerApiKey.Normalize(input));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void ResolvesSourceFromPlatformAndSavedPreference(bool isMacOS, bool savedPreference, bool expected)
    {
        var settings = new LauncherSettings { UseManiaTracker = savedPreference };

        Assert.Equal(expected, settings.UseManiaTrackerForPlatform(isMacOS));
        Assert.Equal(savedPreference, settings.UseManiaTracker);
    }

    [Fact]
    public void LazerChangesMapAndActivityIndependently()
    {
        var state = new LazerFeedState(true, null, false);
        state = Apply(state, """
            {"type":"BeatmapStateWebSocketMessage","ruleset_id":3,
             "beatmap":{"beatmap_id":123,"beatmapset_id":456,"difficulty_name":"Expert","bpm":216,
                        "star_rating":5.2,"metadata":{"artist":"Artist","title":"Song","author":"Mapper"}},
             "mods":[{"acronym":"DT","settings":{"speed_change":1.2}}]}
            """);

        var map = Assert.IsType<LazerSelection>(state.Map);
        Assert.Equal(123, map.OnlineId);
        Assert.Equal("Mapper", map.Beatmap.Mapper);
        Assert.Equal("216", map.Beatmap.BpmLabel);
        Assert.Equal(1.2, map.Rate);
        Assert.True(map.SupportedMods);

        state = Apply(state, """{"type":"UserActivityWebSocketMessage","status":"InSoloGame"}""");
        Assert.True(state.IsPlaying);
        Assert.Same(map, state.Map);

        state = Apply(state, """
            {"type":"BeatmapStateWebSocketMessage","ruleset_id":3,
             "beatmap":{"beatmap_id":123,"beatmap_hash":"edited-hash","status":"LocallyModified"}}
            """);
        var editedMap = Assert.IsType<LazerSelection>(state.Map);
        Assert.Equal(0, editedMap.OnlineId);
        Assert.Equal("edited-hash", editedMap.Beatmap.Id);

        state = Apply(state, """{"type":"BeatmapStateWebSocketMessage","ruleset_id":0,"beatmap":{}}""");
        Assert.Null(state.Map);
    }

    [Fact]
    public async Task ChartRequestUsesExactRateAndDoesNotFallBackToAnUnmodifiedRating()
    {
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(request =>
        {
            Assert.Equal("https://api.mania-tracker.com/api/public/v1/beatmaps/123?rates=1.2", request.RequestUri?.AbsoluteUri);
            Assert.Equal("Bearer test-key", request.Headers.Authorization?.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"beatmapId":123,"keyCount":4,"lnShare":0.35,"msd":{"Overall":20},
                    "rates":[{"rate":1.2,"msd":null}]}
                    """)
            };
        }), "test-key");
        var result = await ratings.GetChartAsync(123, 1.2, CancellationToken.None);

        Assert.Null(result.Rating);
        Assert.Equal(4, result.Keys);
        Assert.Equal(35, result.LnPercent);
        Assert.Equal("tracker.chart_unavailable", result.StatusKey);
    }

    [Fact]
    public async Task CustomHalfTimeUsesItsOwnRatingAndCacheEntryAfterTheDefaultRate()
    {
        var requests = new List<string>();
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(request =>
        {
            requests.Add(Assert.IsType<Uri>(request.RequestUri).Query);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"beatmapId":123,"msd":{"Overall":30},"dan":{"family":"rc","label":"Delta"},
                     "rates":[{"rate":0.75,"msd":{"Overall":22},"dan":{"family":"rc","label":"8"}},
                              {"rate":0.95,"msd":{"Overall":29},"dan":{"family":"rc","label":"Gamma+"}}]}
                    """)
            };
        }), "test-key");
        var state = new LazerFeedState(true, null, false);

        async Task<string> ReadDanAsync(string mods)
        {
            state = Apply(state, $$"""
                {"type":"BeatmapStateWebSocketMessage","ruleset_id":3,"beatmap":{"beatmap_id":123},"mods":{{mods}}}
                """);
            var map = Assert.IsType<LazerSelection>(state.Map);
            var chart = await ratings.GetChartAsync(map.OnlineId, map.Rate, CancellationToken.None);
            return Assert.Single(Assert.IsType<ManiaTrackerChartRatings.Rating>(chart.Rating).Ranks).Value;
        }

        Assert.Equal("8", await ReadDanAsync("""[{"acronym":"HT"}]"""));
        Assert.Equal("Gamma+", await ReadDanAsync("""[{"acronym":"HT","settings":{"speed_change":0.9500000000000001}}]"""));
        Assert.Equal("Delta", await ReadDanAsync("[]"));
        Assert.Equal("Gamma+", await ReadDanAsync("""[{"acronym":"HT","settings":{"speed_change":0.95}}]"""));
        Assert.Equal(["?rates=0.75", "?rates=0.95", ""], requests);
    }

    [Fact]
    public async Task ChartCacheSurvivesReopeningAndExpiresAfterSevenDaysPerMapAndRate()
    {
        var directory = Directory.CreateTempSubdirectory("mania-tracker-test-");
        var clock = new TrackerClock();
        var requests = new List<string>();
        HttpResponseMessage Respond(HttpRequestMessage request)
        {
            var uri = Assert.IsType<Uri>(request.RequestUri);
            requests.Add(uri.PathAndQuery);
            var id = uri.AbsolutePath.EndsWith("/456", StringComparison.Ordinal) ? 456 : 123;
            return ChartResponse(id);
        }

        try
        {
            using (var initial = new ManiaTrackerChartRatings(new TrackerHandler(Respond), "test-key", directory.FullName, clock))
            {
                Assert.Equal("tracker.ready", (await initial.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
                Assert.Equal("tracker.ready", (await initial.GetChartAsync(456, 1, CancellationToken.None)).StatusKey);
                Assert.Equal("tracker.cached", (await initial.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
                Assert.Equal("tracker.ready", (await initial.GetChartAsync(123, 1.2, CancellationToken.None)).StatusKey);
            }

            clock.Now += TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1);
            using var reopened = new ManiaTrackerChartRatings(new TrackerHandler(Respond), "test-key", directory.FullName, clock);
            var cached = await reopened.GetChartAsync(123, 1.2, CancellationToken.None);
            Assert.Equal("tracker.cached", cached.StatusKey);
            var rating = Assert.IsType<ManiaTrackerChartRatings.Rating>(cached.Rating);
            Assert.Equal(25, Assert.Single(rating.Skills).Value);
            Assert.Equal("8+", Assert.Single(rating.Ranks).Value);
            Assert.Equal(4, cached.Keys);
            Assert.Equal(35, cached.LnPercent);
            Assert.Equal(3, requests.Count);

            clock.Now += TimeSpan.FromSeconds(1);
            Assert.Equal("tracker.ready", (await reopened.GetChartAsync(123, 1.2, CancellationToken.None)).StatusKey);
            Assert.Equal("tracker.cached", (await reopened.GetChartAsync(123, 1.2, CancellationToken.None)).StatusKey);
            Assert.Equal(
                ["/api/public/v1/beatmaps/123", "/api/public/v1/beatmaps/456",
                 "/api/public/v1/beatmaps/123?rates=1.2", "/api/public/v1/beatmaps/123?rates=1.2"],
                requests);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task UnavailableRatingIsRetriedAfterTheShortCooldown()
    {
        var clock = new TrackerClock();
        var requests = 0;
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(_ =>
            ++requests == 1 ? new HttpResponseMessage(HttpStatusCode.NotFound) : ChartResponse(123)),
            "test-key", clock: clock);

        Assert.Equal("tracker.chart_unavailable", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal("tracker.chart_unavailable", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal(1, requests);

        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal("tracker.ready", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task TemporaryFailureReturnsTheSameDeadlineUntilTheCooldownExpires()
    {
        var clock = new TrackerClock();
        var requests = 0;
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(_ =>
            ++requests == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : ChartResponse(123)),
            "test-key", clock: clock);

        var failed = await ratings.GetChartAsync(123, 1, default);
        Assert.Equal("tracker.request_failed", failed.StatusKey);
        Assert.Equal(clock.Now.AddMinutes(1), failed.RetryAt);
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Equal(failed, await ratings.GetChartAsync(123, 1, default));
        Assert.Equal(1, requests);
        clock.Now += TimeSpan.FromSeconds(1);
        var recovered = await ratings.GetChartAsync(123, 1, default);
        Assert.Equal("tracker.ready", recovered.StatusKey);
        Assert.Null(recovered.RetryAt);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ARejectedKeyDoesNotBlockTheNextRequest()
    {
        var requests = 0;
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(_ =>
            ++requests == 1 ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : ChartResponse(123)), "test-key");

        Assert.Equal("tracker.key_rejected", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal("tracker.ready", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task RetryAfterPausesNewRequestsButKeepsCachedRatingsAvailable()
    {
        var clock = new TrackerClock();
        var requests = 0;
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(_ =>
        {
            var response = ++requests == 2 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : ChartResponse(123);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
            return response;
        }), "test-key", clock: clock);

        Assert.Equal("tracker.ready", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal("tracker.rate_limited", (await ratings.GetChartAsync(123, 1.2, CancellationToken.None)).StatusKey);
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal("tracker.rate_limited", (await ratings.GetChartAsync(456, 1, CancellationToken.None)).StatusKey);
        Assert.Equal("tracker.cached", (await ratings.GetChartAsync(123, 1, CancellationToken.None)).StatusKey);
        Assert.Equal(2, requests);

        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal("tracker.ready", (await ratings.GetChartAsync(123, 1.2, CancellationToken.None)).StatusKey);
        Assert.Equal(3, requests);
    }

    [Theory]
    [InlineData("companella")]
    [InlineData("companella-radar")]
    [InlineData("mania-tracker-like")]
    public void TrackerDocumentUsesTheSelectedSkinWithoutTheTosuAdapter(string preset)
    {
        var settings = new LauncherSettings { AnalyzerProviderId = "missing", OverlayPresetId = preset };
        var presentation = new OverlayPresentationService();
        var scripts = presentation.Build(settings, overlayMode: false, useManiaTracker: true);

        Assert.Contains("id=\"tracker-host\"", presentation.ReadTrackerDocument(), StringComparison.Ordinal);
        Assert.Contains("overlay-summary-star", scripts.SetupScript, StringComparison.Ordinal);
        Assert.Contains("__overlayRenderViewState", scripts.ObserverScript, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v2", scripts.ObserverScript, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionRetriesAfterBackoffAndHonoursSelectionChanges(bool changeMap)
    {
        var directory = Directory.CreateTempSubdirectory("tracker-retry-");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var requests = new List<int>();
        using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(request =>
        {
            var id = int.Parse(request.RequestUri!.Segments[^1], System.Globalization.CultureInfo.InvariantCulture);
            requests.Add(id);
            if (requests.Count > 1)
            {
                return ChartResponse(id);
            }

            var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return limited;
        }), "test-key");
        var frames = Channel.CreateUnbounded<ManiaTrackerFrame>();
        var feed = Channel.CreateUnbounded<LazerFeedState>();
        var session = ManiaTrackerSession.RunAsync(frame => frames.Writer.TryWrite(frame), ratings, new(directory.FullName),
            async (publish, ct) =>
            {
                await foreach (var state in feed.Reader.ReadAllAsync(ct))
                {
                    publish(state);
                }
            }, null, (_, _) => throw new InvalidOperationException(), stop.Token);
        try
        {
            var map = new LazerSelection(new BeatmapSnapshot { Id = "123" }, 123, 1, null, true);
            feed.Writer.TryWrite(new(true, map, false));
            await ReadStatusAsync("tracker.rate_limited");
            if (changeMap)
            {
                map = map with
                {
                    OnlineId = 456,
                    Beatmap = new BeatmapSnapshot { Id = "456" }
                };
                feed.Writer.TryWrite(new(true, map, false));
            }

            var ready = await ReadStatusAsync("tracker.ready");
            Assert.Equal(map.Beatmap.Id, ready.View.BeatmapId);
            Assert.Equal(new[] { 123, map.OnlineId }, requests);
        }
        finally
        {
            feed.Writer.TryComplete();
            await session;
            directory.Delete(recursive: true);
        }

        async Task<ManiaTrackerFrame> ReadStatusAsync(string status)
        {
            while (true)
            {
                var frame = await frames.Reader.ReadAsync(stop.Token);
                if (frame.StatusKey == status)
                {
                    return frame;
                }
            }
        }
    }

    [Fact]
    public async Task TosuPersistsThePlayDanCalculatedFromTheApiChart()
    {
        var directory = Directory.CreateTempSubdirectory("tracker-play-dan-");
        try
        {
            using var ratings = new ManiaTrackerChartRatings(new TrackerHandler(_ => ChartResponse(123)), "test-key");
            var history = new PlayMsdHistory(directory.FullName);
            var beatmap = new TosuBeatmapSnapshot(new BeatmapIdentity("123", "hash"), "chart", new(), 1.2, [], DateTimeOffset.UtcNow)
            {
                FinalAccuracy = 0.96
            };
            var local = new AnalysisSnapshot { Difficulty = new() { PerformanceMsd = 20, PerformanceProvider = "MinaCalc" } };
            var view = await HeadlessAnalysisController.ApplyChartAndPlayRatingsAsync(beatmap, local, ratings, history, true, default);
            Assert.Equal(8.34, Assert.Single(view.Ranks).NumericValue);
            Assert.Equal(8.34, view.Difficulty.PerformanceDan?.NumericValue);
            var saved = await history.ApplySavedOsuAsync(123, new(), default);
            Assert.Equal(view.Difficulty.PerformanceDan, saved.Difficulty.PerformanceDan);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static LazerFeedState Apply(LazerFeedState state, string json)
    {
        using var message = JsonDocument.Parse(json);
        return LazerBeatmapFeed.ApplyMessage(state, message.RootElement);
    }

    private static HttpResponseMessage ChartResponse(int id) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$$"""
            {"beatmapId":{{{id}}},"keyCount":4,"lnShare":0.35,"msd":{"Overall":20},
             "rates":[{"rate":1.2,"msd":{"Overall":25},"dan":{"family":"rc","label":"8+","value":8.34}}]}
            """)
    };

    private sealed class TrackerClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TrackerHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}

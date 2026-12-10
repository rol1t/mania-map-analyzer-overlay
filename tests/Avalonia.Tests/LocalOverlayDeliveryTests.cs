using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LocalOverlayDeliveryTests
{
    [Fact]
    public async Task AnUnresponsiveLazerHandshakeDoesNotBlockTheNextProbe()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var feed = new LazerBeatmapFeed { Endpoint = new($"ws://127.0.0.1:{address.Port}/") };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var run = feed.RunAsync(_ => { }, stop.Token);
        try
        {
            using var silentServer = await listener.AcceptTcpClientAsync(stop.Token);
            using var retry = await listener.AcceptTcpClientAsync(stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(2.75));
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await run;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
        }
    }

    [Fact]
    public async Task TwentyLocalSelectionsPublishOneFinalCardEachWithTheOriginalStars()
    {
        var profile = Directory.CreateTempSubdirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var output = Channel.CreateUnbounded<LocalGameFrame>();
        var delivered = 0;
        var searched = 0;
        try
        {
            await LocalGameSession.RunAsync(frame =>
            {
                delivered++;
                output.Writer.TryWrite(frame);
            }, new PlayMsdHistory(profile.FullName), async (report, stop) =>
            {
                for (var selection = 1; selection <= 20; selection++)
                {
                    var map = new LazerSelection(new BeatmapSnapshot { Title = $"Song {selection}" }, selection, 1, 4.85, true);
                    report(new(true, map, false));
                    report(new(true, map with
                    {
                    }, false));
                    var frame = await output.Reader.ReadAsync(stop);
                    Assert.Equal(map.Beatmap.Title, frame.View.Beatmap.Title);
                    Assert.False(frame.View.AnalysisPending);
                    Assert.Equal(4.85, frame.View.Difficulty.StarRating);
                }
            }, (_, _) => throw new InvalidOperationException("The fixture supplies local ratings directly."), deadline.Token,
                automaticHistory: false, personalize: false, resolveSelection: (_, snapshot, _) =>
                {
                    searched++;
                    return Task.FromResult<(AnalysisSnapshot, string, DateTimeOffset?, PracticeChartData?, LazerChartAssets?)>(
                        (snapshot, "tracker.local_ready", null, null, null));
                });

            Assert.Equal(20, delivered);
            Assert.Equal(20, searched);
        }
        finally
        {
            profile.Delete(recursive: true);
        }
    }

    [Fact]
    public void RepeatedDisconnectionPublishesOnceAndReconnectPreservesTransitions()
    {
        var sent = new List<LazerFeedState>();
        var transitions = new LazerFeedTransitions(sent.Add);
        for (var i = 0; i < 20; i++)
        {
            transitions.Publish(new(false, null, false));
        }

        Assert.Single(sent);
        transitions.Publish(new(true, null, false));
        transitions.Publish(new(true, null, true));
        transitions.Publish(new(false, null, false));
        transitions.Publish(new(false, null, false));
        Assert.Equal(new[] { false, true, true, false }, sent.Select(state => state.Connected));
        Assert.True(sent[2].IsPlaying);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlayCollectionBehaviorClearsConflictingFlagsAndPreservesUnrelatedOnes(bool stageManager)
    {
        const uint unrelated = (1u << 6) | (1u << 21);
        const uint stageAuxiliary = 1u << 17;
        const uint fullscreenConflicts = (1u << 1) | (1u << 7) | (1u << 9);
        var original = (nuint)(unrelated | fullscreenConflicts | (stageManager ? stageAuxiliary : 0));
        var mask = MacOverlayCollectionBehavior.ForOverlay(original, stageManager);
        var expected = (nuint)(unrelated | (1u << 0) | (1u << 8) | (stageManager ? 1u << 18 : 0));
        Assert.Equal(expected, mask);
        Assert.Equal(mask, MacOverlayCollectionBehavior.ForOverlay(mask, stageManager));
    }
}

using System.Threading.Channels;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class ManiaTrackerSession : IAsyncDisposable
{
    private static readonly TimeSpan _selectionSettleDelay = TimeSpan.FromMilliseconds(200);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public ManiaTrackerSession(Action<ManiaTrackerFrame> publish, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate)
    {
        _loop = Task.Run(async () =>
        {
            using var ratings = new ManiaTrackerChartRatings();
            await RunAsync(publish, ratings, new PlayMsdHistory(AppPaths.PlayMsdDirectory), new LazerBeatmapFeed().RunAsync,
                OsuScoreCredentials.Read(), calculate, _stop.Token).ConfigureAwait(false);
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        finally
        {
            _stop.Dispose();
        }
    }

    internal static async Task RunAsync(Action<ManiaTrackerFrame> publish, ManiaTrackerChartRatings ratings,
        PlayMsdHistory history, Func<Action<LazerFeedState>, CancellationToken, Task> runFeed,
        OsuScoreCredentials? credentials, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        CancellationToken cancellationToken)
    {
        var updates = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
        var attempts = Channel.CreateUnbounded<LazerCompletedPlay>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true
        });
        DateTimeOffset? retryAt = null;
        using var retryTimer = new Timer(_ => updates.Writer.TryWrite(true), null, Timeout.Infinite, Timeout.Infinite);
        var observer = new LazerPlayObserver();
        FeedUpdate? latest = null;
        var selectionChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScoreProgress? scoreProgress = null;
        using var feedStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        void PublishScoreProgress(int mapId, string status)
        {
            Volatile.Write(ref scoreProgress, new(mapId, status));
            updates.Writer.TryWrite(true);
        }

        var scores = credentials is null ? Task.CompletedTask :
            WatchScoresAsync(credentials, ratings, history, calculate, attempts.Reader, PublishScoreProgress, feedStop.Token);
        var feed = WatchFeedAsync(runFeed, updates.Writer, state =>
        {
            var previousSelectionChanged = selectionChanged;
            if (Volatile.Read(ref latest)?.State.Map != state.Map)
            {
                selectionChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            Volatile.Write(ref latest, new(state, selectionChanged.Task));
            if (previousSelectionChanged != selectionChanged)
            {
                previousSelectionChanged.TrySetResult();
            }
            if (credentials is not null && observer.Observe(state, DateTimeOffset.UtcNow) is { } play)
            {
                attempts.Writer.TryWrite(play);
            }
        }, feedStop.Token);
        LazerSelection? resolvedMap = null;
        AnalysisSnapshot? resolved = null;
        string? resolvedStatus = null;
        long version = 0;
        try
        {
            await foreach (var _ in updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (Volatile.Read(ref latest) is not { } update)
                {
                    continue;
                }

                var state = update.State;
                if (state.Map is not { } map)
                {
                    retryAt = null;
                    retryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    resolvedMap = null;
                    resolved = null;
                    resolvedStatus = null;
                    var status = !ratings.Enabled ? "tracker.key_missing" :
                        state.Connected ? "tracker.waiting_map" : "tracker.waiting_lazer";
                    publish(BuildFrame(state, new(), status, ++version));
                    continue;
                }

                if (map != resolvedMap || resolved is null || retryAt <= DateTimeOffset.UtcNow)
                {
                    retryTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    var pending = new AnalysisSnapshot
                    {
                        Beatmap = map.Beatmap,
                        Difficulty = new()
                        {
                            ChartRate = map.Rate,
                            StarRating = map.Stars,
                            StarRatingProvider = "osu!lazer",
                            StarRatingAlgorithm = "osu!lazer"
                        }
                    };
                    var pendingWithHistory = await history.ApplySavedOsuAsync(map.OnlineId, pending, cancellationToken).ConfigureAwait(false);
                    if (update.SelectionChanged.IsCompleted)
                    {
                        continue;
                    }
                    publish(BuildFrame(state, pendingWithHistory, "tracker.loading", ++version, pending: true));
                    using var requestStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var request = ResolveAsync(ratings, map, pending, requestStop.Token);
                    if (await Task.WhenAny(request, update.SelectionChanged).ConfigureAwait(false) != request)
                    {
                        await requestStop.CancelAsync().ConfigureAwait(false);
                        try
                        {
                            await request.ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (requestStop.IsCancellationRequested)
                        {
                        }
                        continue;
                    }
                    (resolved, resolvedStatus, retryAt) = await request.ConfigureAwait(false);
                    resolvedMap = map;
                }

                if (retryAt is { } deadline)
                {
                    // A long Retry-After may exceed the native timer limit. Recheck the absolute deadline on wake.
                    var delayMs = Math.Clamp((deadline - DateTimeOffset.UtcNow).TotalMilliseconds, 1, TimeSpan.FromDays(1).TotalMilliseconds);
                    retryTimer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(delayMs)), Timeout.InfiniteTimeSpan);
                }

                var withHistory = await history.ApplySavedOsuAsync(map.OnlineId, resolved, cancellationToken).ConfigureAwait(false);
                if (ReferenceEquals(update, Volatile.Read(ref latest)))
                {
                    var status = resolvedStatus ?? "tracker.request_failed";
                    var progress = Volatile.Read(ref scoreProgress);
                    if (!state.IsPlaying && progress?.OnlineId == map.OnlineId && status is "tracker.ready" or "tracker.cached")
                    {
                        status = progress.StatusKey;
                    }

                    publish(BuildFrame(state, withHistory, status, ++version));
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Error("Running Mania Tracker mode", exception, userVisible: false);
            publish(BuildFrame(new(false, null, false), new(), "tracker.request_failed", ++version));
        }
        finally
        {
            await feedStop.CancelAsync().ConfigureAwait(false);
            attempts.Writer.TryComplete();
            await Task.WhenAll(feed, scores).ConfigureAwait(false);
        }
    }

    private static async Task WatchFeedAsync(
        Func<Action<LazerFeedState>, CancellationToken, Task> runFeed,
        ChannelWriter<bool> writer,
        Action<LazerFeedState> remember,
        CancellationToken cancellationToken)
    {
        try
        {
            await runFeed(state =>
            {
                remember(state);
                writer.TryWrite(true);
            }, cancellationToken).ConfigureAwait(false);
            writer.TryComplete();
        }
        catch (Exception exception)
        {
            writer.TryComplete(exception);
        }
    }

    private static async Task WatchScoresAsync(OsuScoreCredentials credentials, ManiaTrackerChartRatings charts,
        PlayMsdHistory history, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        ChannelReader<LazerCompletedPlay> attempts, Action<int, string> report, CancellationToken cancellationToken)
    {
        using var osu = new OsuSubmittedScoreClient(credentials);
        using var localReplays = LazerLocalReplays.Open();
        var scorer = new LazerPlayRating(osu, localReplays, charts, history, calculate);
        try
        {
            await foreach (var attempt in attempts.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = attempt.Map.OnlineId;
                report(id, "tracker.score_waiting");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(75));
                try
                {
                    var status = await scorer.RateAsync(attempt, status => report(id, status), timeout.Token).ConfigureAwait(false);
                    report(id, status);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    report(id, "tracker.score_expired");
                    AppLogger.Debug("Searching for a submitted osu!lazer score", $"Beatmap {id}, play ended {attempt.EndedAt:O}: timed out.");
                }
                catch (Exception exception)
                {
                    AppLogger.Warning("Rating a submitted osu!lazer score", $"Beatmap {id}.", exception);
                    report(id, "tracker.score_failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task<(AnalysisSnapshot Snapshot, string Status, DateTimeOffset? RetryAt)> ResolveAsync(
        ManiaTrackerChartRatings ratings, LazerSelection map, AnalysisSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (map.OnlineId <= 0)
        {
            return (snapshot, "tracker.local_map", null);
        }
        if (!map.SupportedMods || map.Rate is < 0.5 or > 2)
        {
            return (snapshot, "tracker.mods_unavailable", null);
        }

        // Selecting a speed mod can emit its default rate before the slider value arrives.
        await Task.Delay(_selectionSettleDelay, cancellationToken).ConfigureAwait(false);
        var chart = await ratings.GetChartAsync(map.OnlineId, map.Rate, cancellationToken).ConfigureAwait(false);
        AppLogger.Debug("Reading ManiaTracker chart rating",
            FormattableString.Invariant($"Beatmap {map.OnlineId}, rate {map.Rate:0.######}, {chart.StatusKey}."));
        return (snapshot with
        {
            Difficulty = snapshot.Difficulty with
            {
                Keys = chart.Keys,
                LnPercent = chart.LnPercent,
                MsdProvider = chart.Rating is null ? string.Empty : ManiaTrackerChartRatings.ProviderName
            },
            Skills = chart.Rating?.Skills ?? [],
            Ranks = chart.Rating?.Ranks ?? []
        }, chart.StatusKey, chart.RetryAt);
    }

    private static ManiaTrackerFrame BuildFrame(
        LazerFeedState state, AnalysisSnapshot snapshot, string status, long version, bool pending = false) =>
        new(state.Connected, status, new OverlayViewState
        {
            Version = version,
            Producer = "mania-tracker",
            BeatmapId = snapshot.Beatmap.Id,
            AnalysisPending = pending,
            Beatmap = snapshot.Beatmap,
            Gameplay = new() { IsPlaying = state.Connected ? state.IsPlaying : null },
            Difficulty = pending ? snapshot.Difficulty with { StarRating = null } : snapshot.Difficulty,
            Ranks = snapshot.Ranks,
            Skills = snapshot.Skills
        });

    private sealed record FeedUpdate(LazerFeedState State, Task SelectionChanged);
    private sealed record ScoreProgress(int OnlineId, string StatusKey);
}

internal sealed record ManiaTrackerFrame(bool Connected, string StatusKey, OverlayViewState View);

internal sealed class LazerPlayObserver
{
    private DateTimeOffset? _startedAt;
    private LazerSelection? _playingMap;

    public LazerCompletedPlay? Observe(LazerFeedState state, DateTimeOffset now)
    {
        if (state.Connected && state.IsPlaying)
        {
            _startedAt ??= now;
            _playingMap ??= state.Map;
            return null;
        }

        var completed = state.Connected && _startedAt is { } start &&
            _playingMap is { OnlineId: > 0, SupportedMods: true, Rate: >= 0.5 and <= 2 } map
                ? new LazerCompletedPlay(map, start, now) : null;
        _startedAt = null;
        _playingMap = null;
        return completed;
    }
}

using System.Threading.Channels;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class LocalGameSession : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly PlayMsdHistory _history = new(AppPaths.PlayMsdDirectory);
    private readonly Channel<bool> _updates = CreateUpdates();

    public void RefreshHistory() => _updates.Writer.TryWrite(true);
    public void SelectHistoryPlayer(string player)
    {
        _history.Player = player;
        RefreshHistory();
    }

    private static Channel<bool> CreateUpdates() => Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true
    });

    public LocalGameSession(Action<LocalGameFrame> publish, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        string? historyPlayer, LocalLibrary library, string? lazerPlayer, bool automaticOsuHistory = true, string? automaticOwner = null,
        bool personalizeOsu = true)
    {
        _history.Player = historyPlayer;
        _loop = Task.Run(async () =>
        {
            var cache = LazerChartCache.OpenInstalled();
            Task<LazerPlayMsdResult?> Rate(LazerPlayMsdInput input, CancellationToken token) =>
                cache.CalculateAsync(input, calculate, token);

            var game = library == LocalLibrary.Etterna ? LocalGame.Etterna : LocalGame.Stable;
            var clients = new LocalClientSelection(publish, library);
            var lazer = new LazerBeatmapFeed { CanProbe = clients.CanProbe, TryAccept = clients.TryAttach };
            var lazerHistory = library == LocalLibrary.OsuMania ? _history : new PlayMsdHistory(AppPaths.PlayMsdDirectory) { Player = lazerPlayer };
            Task RunFeed(Action<LazerFeedState> report, CancellationToken token) =>
                lazer.RunAsync(state =>
                {
                    if (!state.Connected)
                    {
                        clients.Detach();
                    }
                    report(state);
                }, token);

            await Task.WhenAll(
                RunAsync(clients.PublishLazer, lazerHistory, RunFeed, Rate, _stop.Token, _updates,
                    automaticOsuHistory, automaticOwner, personalizeOsu),
                ExternalGameSession.WatchAsync(game, _history, clients.PublishExternal, Rate, _stop.Token,
                    automaticHistory: game == LocalGame.Etterna || automaticOsuHistory,
                    automaticOwner: game == LocalGame.Etterna ? null : automaticOwner,
                    personalize: game == LocalGame.Etterna || personalizeOsu)).ConfigureAwait(false);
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

    internal static async Task RunAsync(Action<LocalGameFrame> publish,
        PlayMsdHistory history, Func<Action<LazerFeedState>, CancellationToken, Task> runFeed,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        CancellationToken cancellationToken, Channel<bool>? updates = null, bool automaticHistory = true,
        string? automaticOwner = null, bool personalize = true,
        Func<LazerSelection, AnalysisSnapshot, CancellationToken, Task<(AnalysisSnapshot Snapshot, string Status,
            DateTimeOffset? Retry, PracticeChartData? Practice, LazerChartAssets? Assets)>>? resolveSelection = null)
    {
        updates ??= CreateUpdates();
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
        void PublishScoreProgress(LazerSelection map, string status)
        {
            Volatile.Write(ref scoreProgress, new(map, status));
            updates.Writer.TryWrite(true);
        }

        using var library = new LazerLibrary(LazerLocalReplays.DefaultStorage());
        var scores = automaticHistory
            ? WatchScoresAsync(library, history, calculate, attempts.Reader, PublishScoreProgress, feedStop.Token, automaticOwner)
            : Task.CompletedTask;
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
            if (automaticHistory && observer.Observe(state, DateTimeOffset.UtcNow, includeUnrated: true) is { } play)
            {
                attempts.Writer.TryWrite(play);
            }
        }, feedStop.Token);
        LazerSelection? resolvedMap = null;
        AnalysisSnapshot? resolved = null;
        string? resolvedStatus = null;
        LazerChartAssets? resolvedAssets = null;
        PracticeChartData? practice = null;
        var profile = new LocalPracticeProfile();
        Task<PracticeCalibration?>? calibration = null;
        IReadOnlyList<PlayMsdHistory.PlayResult>? calibrationArchive = null;
        string? calibrationOwner = null;

        async Task<(AnalysisSnapshot Snapshot, string Status, DateTimeOffset? Retry, PracticeChartData? Practice, LazerChartAssets? Assets)> ResolveSelectionAsync(
            LazerSelection map, AnalysisSnapshot pending, CancellationToken token)
        {
            var (snapshot, status, retry, assets) = await ResolveAsync(library, calculate, map, pending, token).ConfigureAwait(false);
            PracticeChartData? data = null;
            try
            {
                if (status is ("tracker.local_ready" or "tracker.local_failed") && assets is { Hash: var fileHash })
                {
                    data = await PracticeChartCatalog.ReadAsync(library, fileHash, map.Rate, calculate, token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                AppLogger.Warning("Reading map practice information", ex.Message);
            }
            return (snapshot, status, retry, data, assets);
        }

        long version = 0;
        try
        {
            await foreach (var signal in updates.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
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
                    var status = state.Connected ? "tracker.waiting_map" : "tracker.waiting_lazer";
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
                    if (ShouldShowPending(map))
                    {
                        if (update.SelectionChanged.IsCompleted)
                        {
                            continue;
                        }
                        publish(BuildFrame(state, pending, "tracker.loading", ++version, pending: true));
                    }

                    using var requestStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var request = (resolveSelection ?? ResolveSelectionAsync)(map, pending, requestStop.Token);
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
                    (resolved, resolvedStatus, retryAt, practice, resolvedAssets) = await request.ConfigureAwait(false);
                    resolvedMap = map;
                }

                if (retryAt is { } deadline)
                {
                    // A long Retry-After may exceed the native timer limit. Recheck the absolute deadline on wake.
                    var delayMs = Math.Clamp((deadline - DateTimeOffset.UtcNow).TotalMilliseconds, 1, TimeSpan.FromDays(1).TotalMilliseconds);
                    retryTimer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(delayMs)), Timeout.InfiniteTimeSpan);
                }

                var withHistory = resolved;
                var vibro = practice?.Vibro;
                if (vibro is null && (map.Beatmap.Title + " " + map.Beatmap.Version).Contains("vibro", StringComparison.OrdinalIgnoreCase))
                {
                    vibro = new(null, null);
                }

                PracticePlayerContext? personal = null;
                AttemptSummary? attemptsForSelection = null;
                var requestedPlayer = history.Player;
                var selection = BuildFrame(state, resolved, "tracker.local_ready", 0, fileHash: resolvedAssets?.Hash);
                if (personalize)
                {
                    try
                    {
                        var playerProfile = profile.GetAsync(history, cancellationToken);
                        if (!playerProfile.IsCompleted && resolvedStatus == "tracker.local_ready" && ReferenceEquals(update, Volatile.Read(ref latest)))
                        {
                            var chart = resolved with
                            {
                                Difficulty = resolved.Difficulty with
                                {
                                    ScrollVelocity = practice?.ScrollVelocity,
                                    Vibro = vibro
                                }
                            };
                            publish(BuildFrame(state, chart, resolvedStatus, ++version, fileHash: resolvedAssets?.Hash, artwork: resolvedAssets?.Cover));
                        }
                        personal = await playerProfile.ConfigureAwait(false);
                        if (ReferenceEquals(update, Volatile.Read(ref latest)))
                        {
                            attemptsForSelection = personal.History?.Read(selection, personal.Owner);
                            withHistory = await history.ApplySelectedPlayAsync(resolved, attemptsForSelection?.Latest, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        AppLogger.Warning("Reading player practice profile", ex.Message);
                    }
                }
                var supportsPractice = vibro is null && map.ModsKnown && map.ModSettingsKey is null &&
                    resolved.Difficulty.Keys == 4 && map.ModKey.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .All(mod => mod is "NM" or "DT" or "NC" or "HT" or "DC" or "MR");
                var estimate = supportsPractice ? PracticeAdvisor.Estimate(personal?.Profile, practice?.Skills) : null;
                PracticeForecastSnapshot? forecast = null;
                if (estimate is not null && personal is { Archive: { } archive, Owner: { } owner })
                {
                    if (!state.IsPlaying && (!ReferenceEquals(calibrationArchive, archive) || owner != calibrationOwner || calibration?.IsCanceled == true))
                    {
                        calibrationArchive = archive;
                        calibrationOwner = owner;
                        calibration = PracticeCalibrationCache.For(archive, owner, LazerReplayImport.InstalledVersion.Value, feedStop.Token);
                        _ = RefreshAfterCalibrationAsync(calibration, updates.Writer, feedStop.Token);
                    }
                    if (ReferenceEquals(calibrationArchive, archive) && owner == calibrationOwner && calibration?.IsCompletedSuccessfully == true)
                    {
                        var conditions = AttemptConditions.Create("lazer", resolved.Difficulty.Keys, map.Rate, map.ModKey, map.ModSettingsKey);
                        var variant = personal.History?.CanonicalVariant(selection.FileHash, selection.BeatmapChecksum, conditions);
                        forecast = PracticePersonalization.Predict(calibration.Result, variant, map.Beatmap.Artist + " – " + map.Beatmap.Title,
                            estimate, practice, null, personal.Profile);
                    }
                }
                withHistory = withHistory with
                {
                    Difficulty = withHistory.Difficulty with
                    {
                        Practice = estimate,
                        PersonalPractice = PracticePersonalization.Describe(attemptsForSelection, estimate,
                            resolved.Difficulty.Keys == 4 && vibro is null ? practice : null, personal?.Profile,
                            vibro is null ? resolved.Skills : null, forecast),
                        ScrollVelocity = practice?.ScrollVelocity,
                        Vibro = vibro
                    }
                };
                if (ReferenceEquals(update, Volatile.Read(ref latest)) && requestedPlayer == history.Player)
                {
                    var status = resolvedStatus ?? "tracker.request_failed";
                    var progress = Volatile.Read(ref scoreProgress);
                    if (!state.IsPlaying && progress?.Map == map && status == "tracker.local_ready")
                    {
                        status = progress.StatusKey;
                    }

                    publish(BuildFrame(state, withHistory, status, ++version, fileHash: resolvedAssets?.Hash, artwork: resolvedAssets?.Cover)
                        with
                    {
                        PersonalPlayer = personal?.Owner
                    });
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Error("Running the local osu! session", exception, userVisible: false);
            publish(BuildFrame(new(false, null, false), new(), "tracker.request_failed", ++version));
        }
        finally
        {
            await feedStop.CancelAsync().ConfigureAwait(false);
            attempts.Writer.TryComplete();
            await Task.WhenAll(feed, scores).ConfigureAwait(false);
        }
    }

    private static async Task RefreshAfterCalibrationAsync(Task<PracticeCalibration?> fit, ChannelWriter<bool> updates, CancellationToken token)
    {
        try
        {
            if (await fit.WaitAsync(token).ConfigureAwait(false) is not null)
            {
                updates.TryWrite(true);
            }
        }
        catch (OperationCanceledException) when (fit.IsCanceled || token.IsCancellationRequested)
        {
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
            var transitions = new LazerFeedTransitions(state =>
            {
                remember(state);
                writer.TryWrite(true);
            });
            await runFeed(transitions.Publish, cancellationToken).ConfigureAwait(false);
            writer.TryComplete();
        }
        catch (Exception exception)
        {
            writer.TryComplete(exception);
        }
    }

    private static async Task WatchScoresAsync(LazerLibrary library,
        PlayMsdHistory history, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        ChannelReader<LazerCompletedPlay> attempts, Action<LazerSelection, string> report, CancellationToken cancellationToken, string? owner)
    {
        var scorer = new LazerPlayRating(library, history, calculate);
        try
        {
            await foreach (var attempt in attempts.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = attempt.Map.OnlineId;
                if (owner is null)
                {
                    report(attempt.Map, "tracker.score_waiting");
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(75));
                try
                {
                    var status = await scorer.RateAsync(attempt, status => report(attempt.Map, status), timeout.Token, owner).ConfigureAwait(false);
                    if (status is not null)
                    {
                        report(attempt.Map, status);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    report(attempt.Map, "tracker.score_expired");
                    AppLogger.Debug("Searching for a submitted osu!lazer score", $"Beatmap {id}, play ended {attempt.EndedAt:O}: timed out.");
                }
                catch (Exception exception)
                {
                    AppLogger.Warning("Rating a submitted osu!lazer score", $"Beatmap {id}.", exception);
                    report(attempt.Map, "tracker.score_failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task<(AnalysisSnapshot Snapshot, string Status, DateTimeOffset? RetryAt, LazerChartAssets? Assets)> ResolveAsync(
        LazerLibrary library, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        LazerSelection map, AnalysisSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var assets = library.FindChartAssets(map);
        if (!map.SupportedMods || map.Rate is < 0.5 or > 2)
        {
            return (snapshot, "tracker.mods_unavailable", null, assets);
        }

        var bytes = await library.ReadChartAsync(assets?.Hash, cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            return (snapshot, "tracker.local_chart_missing", DateTimeOffset.UtcNow.AddSeconds(10), assets);
        }

        var raw = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if (!LazerPlayRating.IsMania(raw))
        {
            return (snapshot, "tracker.score_unrated", null, assets);
        }

        LazerPlayMsdResult? calculation;
        try
        {
            calculation = await calculate(new(raw, 0, [], map.ModKey.Split(',', StringSplitOptions.RemoveEmptyEntries),
                0, 0, map.Beatmap.OverallDifficulty, map.Rate, null, ChartOnly: true, IncludeTimeline: true), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or System.Text.Json.JsonException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Warning("Calculating the local lazer chart", "Could not rate this chart.", exception);
            return (snapshot, "tracker.local_failed", null, assets);
        }
        if (calculation?.Chart is not { } local)
        {
            return (snapshot, "tracker.score_unrated", null, assets);
        }

        return (snapshot with
        {
            Beatmap = map.OnlineId > 0 ? snapshot.Beatmap : snapshot.Beatmap with
            {
                Id = PlayMsdHistory.LocalChartId(raw)
            },
            Difficulty = snapshot.Difficulty with
            {
                Keys = local.Keys,
                RiceTimeline = local.RiceTimeline,
                LnTimeline = local.LnTimeline,
                Timeline = local.RiceTimeline,
                LnPercent = local.HoldRatio * 100,
                MsdProvider = local.Keys == 7 ? "Prism 0.26" : "MinaCalc"
            },
            Skills = local.Rating.Skills,
            Ranks = local.Rating.Ranks
        }, "tracker.local_ready", null, assets);
    }

    internal static bool ShouldShowPending(LazerSelection map) => map.Stars is null && map.SupportedMods && map.Rate is >= 0.5 and <= 2;

    internal static LocalGameFrame BuildFrame(
        LazerFeedState state, AnalysisSnapshot snapshot, string status, long version, bool pending = false, string client = "lazer",
        string? fileHash = null, string? artwork = null) =>
        new(state.Connected, status, new OverlayViewState
        {
            Version = version,
            Producer = "local",
            GameClient = client,
            BeatmapId = snapshot.Beatmap.Id,
            AnalysisPending = pending,
            Beatmap = snapshot.Beatmap,
            Gameplay = new() { IsPlaying = state.Connected ? state.IsPlaying : null },
            Difficulty = state.Map is { } map ? snapshot.Difficulty with
            {
                ChartRate = snapshot.Difficulty.ChartRate ?? map.Rate,
                ChartMods = map.ModKey,
                ChartConditionsKnown = map.ModsKnown ? null : false,
                StarRating = snapshot.Difficulty.StarRating ?? map.Stars
            } : client == "stable" && snapshot.Difficulty.ChartMods is null
                ? snapshot.Difficulty with
                {
                    ChartConditionsKnown = false
                } : snapshot.Difficulty,
            Ranks = snapshot.Ranks,
            Skills = snapshot.Skills
        }, fileHash, state.Map?.BeatmapHash, artwork, state.Map?.ModSettingsKey,
            state.Map?.ModsKnown ?? (client != "stable" || snapshot.Difficulty.ChartMods is not null));

    private sealed record FeedUpdate(LazerFeedState State, Task SelectionChanged);
    private sealed record ScoreProgress(LazerSelection Map, string StatusKey);
}

internal sealed record LocalGameFrame(bool Connected, string StatusKey, OverlayViewState View, string? FileHash = null,
    string? BeatmapChecksum = null, string? Artwork = null, string? ModSettingsKey = null, bool ConditionsKnown = true,
    string? PersonalPlayer = null)
{
    internal bool HasSelectedMap => Connected && !string.IsNullOrWhiteSpace(View.Beatmap.Title);
}

internal sealed class LazerPlayObserver
{
    private DateTimeOffset? _startedAt;
    private LazerSelection? _playingMap;

    public LazerCompletedPlay? Observe(LazerFeedState state, DateTimeOffset now, bool includeUnrated = false)
    {
        if (state.Connected && state.IsPlaying)
        {
            _startedAt ??= now;
            _playingMap ??= state.Map;
            return null;
        }

        var completed = state.Connected && _startedAt is { } start && _playingMap is { } map &&
            (includeUnrated || map is { SupportedMods: true, Rate: >= 0.5 and <= 2 })
                ? new LazerCompletedPlay(map, start, now) : null;
        _startedAt = null;
        _playingMap = null;
        return completed;
    }
}

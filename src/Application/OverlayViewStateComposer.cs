using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.RealtimeAnalysis;

namespace ManiaMapAnalyzerOverlay.Application;

/// <summary>
/// Composes the current application slots into one immutable presentation
/// state. Realtime data is authoritative for gameplay and Pause Coach, while
/// headless/replay analysis remains in its own slots.
/// </summary>
public static class OverlayViewStateComposer
{
    private static readonly string _presentationEpoch = Guid.NewGuid().ToString("N");

    public static OverlayViewState Compose(OverlayRuntimeState runtime, long? presentationVersion = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        AnalysisSnapshot? analysis = runtime.LatestAnalysis;
        RealtimeAnalysisSnapshot? realtime = runtime.LatestRealtime;
        string beatmapId = FirstNonEmpty(realtime?.BeatmapId, runtime.BeatmapId, analysis?.Beatmap.Id);
        // The reducer intentionally retains the previous completed analysis
        // through transient song-select ids. Never project its difficulty or
        // skills onto a different realtime map while it is being retained.
        bool analysisMatchesBeatmap = analysis is not null &&
            (string.IsNullOrWhiteSpace(analysis.Beatmap.Id) ||
             string.IsNullOrWhiteSpace(beatmapId) ||
             string.Equals(analysis.Beatmap.Id, beatmapId, StringComparison.Ordinal));
        AnalysisSnapshot? presentationAnalysis = analysisMatchesBeatmap ? analysis : null;
        var request = runtime.AnalysisRequest;
        bool analysisPending = presentationAnalysis is null && !string.IsNullOrWhiteSpace(beatmapId) &&
            (request is null || !string.Equals(request.BeatmapId, beatmapId, StringComparison.Ordinal) ||
                request.Status is AnalysisRequestStatus.Running or AnalysisRequestStatus.Pending);
        ReplayOverlaySnapshot? replay = ResolveReplay(runtime, presentationAnalysis, beatmapId);
        var gameplay = runtime.GameplayStateKnown
            ? new GameplaySnapshot
            {
                State = runtime.GameplayState.ToString(),
                IsPlaying = runtime.IsPlaying,
                IsPaused = runtime.IsPaused
            }
            : presentationAnalysis?.Gameplay ?? new GameplaySnapshot();

        return new OverlayViewState
        {
            PresentationEpoch = _presentationEpoch,
            Version = presentationVersion ?? runtime.Version,
            RuntimeVersion = runtime.Version,
            BeatmapGeneration = runtime.BeatmapGeneration,
            Producer = realtime is not null
                ? "native"
                : analysis is not null
                    ? "headless"
                    : "application",
            BeatmapId = beatmapId,
            AnalysisPending = analysisPending,
            Beatmap = presentationAnalysis?.Beatmap is { } beatmap &&
                      (string.IsNullOrWhiteSpace(beatmap.Id) || string.Equals(beatmap.Id, beatmapId, StringComparison.Ordinal))
                ? beatmap
                : new BeatmapSnapshot { Id = beatmapId },
            Gameplay = gameplay,
            Difficulty = presentationAnalysis?.Difficulty ?? new DifficultySnapshot(),
            Ranks = presentationAnalysis?.Ranks ?? Array.Empty<RankEstimate>(),
            Skills = presentationAnalysis?.Skills ?? Array.Empty<SkillMetric>(),
            Replay = replay,
            RealtimeReplay = realtime is not null ? BuildRealtimeReplay(realtime) : null,
            PauseCoach = realtime is not null
                ? PauseCoachSnapshotMapper.ToSnapshot(realtime)
                : presentationAnalysis?.PauseCoach,
            Realtime = realtime,
            Presentation = new OverlayPresentationViewState
            {
                OverlayMode = runtime.OverlayMode,
                VisibilityPolicy = runtime.VisibilityPolicy,
                OsuWindowMinimized = runtime.OsuWindowMinimized,
                DesiredVisibility = runtime.DesiredVisibility,
                Ready = runtime.PresentationReady,
                Visible = runtime.PresentationVisible,
                SurfaceReady = runtime.SurfaceReady,
                ActualVisibility = runtime.ActualVisibility,
                SurfaceGeneration = runtime.PresentationSurfaceGeneration
            }
        };
    }

    /// <summary>
    /// Creates the compatibility AnalysisSnapshot consumed by the current
    /// renderer while the versioned presenter is being migrated. The
    /// composition itself remains application-owned; this adapter can be
    /// removed once the renderer accepts OverlayViewState directly.
    /// </summary>
    public static AnalysisSnapshot ToNativeAnalysisSnapshot(OverlayViewState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        RealtimeAnalysisSnapshot realtime = view.Realtime
            ?? throw new ArgumentException("A native view state requires realtime data.", nameof(view));

        bool? isPlaying = realtime.State switch
        {
            RealtimePlayState.Playing or RealtimePlayState.Paused => true,
            RealtimePlayState.Menu or RealtimePlayState.Results or RealtimePlayState.Replay or RealtimePlayState.Spectating => false,
            _ => null
        };
        bool? isPaused = realtime.State switch
        {
            RealtimePlayState.Paused => true,
            RealtimePlayState.Playing => false,
            _ => null
        };

        return new AnalysisSnapshot
        {
            SchemaVersion = AnalysisSnapshot.CurrentSchemaVersion,
            SourceId = "mania-map-analyser",
            Beatmap = view.Beatmap,
            Gameplay = view.Gameplay with
            {
                State = realtime.State.ToString(),
                IsPlaying = isPlaying,
                IsPaused = isPaused,
                IsFocused = null
            },
            Difficulty = view.Difficulty,
            Ranks = view.Ranks,
            Skills = view.Skills,
            // Exact .osr analysis owns the replay block once it has data.
            // Native realtime remains available as a separate slot and must
            // not erase its per-column/section values during every frame.
            Replay = HasExactReplay(view.Replay) ? view.Replay : view.RealtimeReplay ?? view.Replay,
            PauseCoach = view.PauseCoach ?? PauseCoachSnapshotMapper.ToSnapshot(realtime),
            Extensions = new Dictionary<string, object?>
            {
                ["nativePauseCoach"] = true,
                ["realtimeProducer"] = "native",
                ["runtimeVersion"] = view.RuntimeVersion
            }
        };
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static ReplayOverlaySnapshot BuildRealtimeReplay(RealtimeAnalysisSnapshot realtime) => new()
    {
        MapProgressMs = realtime.MapTimeMs,
        Score = realtime.Score,
        Accuracy = realtime.Accuracy,
        Ur = realtime.UnstableRate,
        MeanMs = realtime.Timing.MeanMs,
        MedianMs = realtime.Timing.MedianMs,
        SdMs = realtime.Timing.StandardDeviationMs,
        SampleCount = realtime.Timing.SampleCount,
        RecentOffsets = realtime.RecentOffsets,
        IsProvisional = true,
        Fidelity = "provisional",
        Reason = "Native Tosu v2 realtime telemetry."
    };

    private static ReplayOverlaySnapshot? ResolveReplay(
        OverlayRuntimeState runtime,
        AnalysisSnapshot? presentationAnalysis,
        string beatmapId)
    {
        ReplayAnalysisRequestSlot? replayRequest = runtime.ReplayRequest;
        if (replayRequest is not null)
        {
            bool sameBeatmap = !string.IsNullOrWhiteSpace(replayRequest.BeatmapId)
                && !string.IsNullOrWhiteSpace(beatmapId)
                && string.Equals(replayRequest.BeatmapId, beatmapId, StringComparison.Ordinal);
            bool sameGeneration = replayRequest.BeatmapGeneration <= 0
                || replayRequest.BeatmapGeneration == runtime.BeatmapGeneration;

            // Once an explicit replay request exists, its slot is the only
            // source allowed to project exact replay data. A running/failed
            // request must not fall back to an older replay embedded in a
            // headless snapshot, which could show results for another file.
            return replayRequest.Status == ReplayRequestStatus.Completed
                && sameBeatmap
                && sameGeneration
                ? replayRequest.Snapshot
                : null;
        }

        // Keep the legacy field readable for snapshots created before the
        // dedicated replay slot was introduced. New imports no longer write
        // this path.
        return presentationAnalysis?.Replay;
    }

    private static bool HasExactReplay(ReplayOverlaySnapshot? replay)
    {
        return replay is not null
            && replay.HasData
            && !replay.IsProvisional
            && !string.Equals(replay.Fidelity, "provisional", StringComparison.OrdinalIgnoreCase);
    }
}

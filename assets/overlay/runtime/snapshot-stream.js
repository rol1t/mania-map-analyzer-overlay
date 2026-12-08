(function () {
  "use strict";
  if (window.__overlaySnapshotStream) return;
  const OVERLAY_VIEW_STATE_SCHEMA_VERSION = 1;
  let present;

  function beatmapKey(snapshot) {
    const beatmap = snapshot && snapshot.beatmap || {};
    const id = String(beatmap.id || "").trim().toLowerCase();
    if (id && id !== "-1" && id !== "0") return `id:${id}`;
    if (beatmap.hash) return "hash:" + String(beatmap.hash).toLowerCase();
    const setId = String(beatmap.setId || "").trim().toLowerCase();
    const version = String(beatmap.version || "").trim().toLowerCase();
    if (setId && setId !== "-1" && setId !== "0" && version) return `set:${setId}|${version}`;
    const values = [beatmap.artist, beatmap.title, beatmap.version]
      .map(function (value) { return String(value || "").trim().toLowerCase(); });
    return values.some(Boolean) ? values.join("|") : "";
  }

  function positiveBeatmapKey(snapshot) {
    const beatmap = snapshot && snapshot.beatmap || {};
    const id = String(beatmap.id || "").trim().toLowerCase();
    if (id && id !== "-1" && id !== "0") return `id:${id}`;
    if (beatmap.hash) return "hash:" + String(beatmap.hash).toLowerCase();
    const setId = String(beatmap.setId || "").trim().toLowerCase();
    const version = String(beatmap.version || "").trim().toLowerCase();
    return setId && setId !== "-1" && setId !== "0" && version ? `set:${setId}|${version}` : "";
  }

  function generationChanged(a, b) {
    const first = a?.beatmapGeneration ?? a?.extensions?.beatmapGeneration;
    const second = b?.beatmapGeneration ?? b?.extensions?.beatmapGeneration;
    return first != null && second != null && first !== second;
  }

  function rankHasValue(entry) {
    const value = String(entry && entry.value || "").trim();
    return value !== "" && value !== "—" && value !== "-";
  }

  function hasText(value) {
    return value != null && String(value).trim() !== "";
  }

  // Native realtime frames intentionally contain only the beatmap identity.
  // The browser adapter normally supplies the full background URL, but a
  // navigation/minimize race can make that frame arrive later (or be absent
  // altogether). Tosu exposes a stable background endpoint keyed by map id,
  // so the renderer can keep the image available without waiting for a
  // second producer.
  function backgroundUrlFor(beatmap) {
    if (!beatmap) return "";
    if (hasText(beatmap.backgroundUrl)) {
      const supplied = String(beatmap.backgroundUrl).trim();
      // Headless metadata may contain a local filename/path rather than a
      // browser URL. Do not turn that into a broken relative CSS URL; fall
      // back to Tosu's HTTP endpoint below.
      if (/^(?:https?:|data:|blob:|\/)/i.test(supplied)) return supplied;
    }
    if (window.__overlayHostConfig?.useManiaTracker) return "";
    const id = String(beatmap.id || "").trim();
    const host = typeof location !== "undefined" && location && location.host
      ? String(location.host)
      : "";
    return id && host
      ? `http://${host}/files/beatmap/background?ts=${encodeURIComponent(id)}`
      : "";
  }

  function mergeBeatmap(previous, current) {
    if (!previous || !current) return current || previous || {};
    const merged = Object.assign({}, previous, current);
    ["id", "setId", "artist", "title", "version", "mapper", "bpmLabel",
      "overallDifficulty", "healthDrain", "backgroundUrl"].forEach(function (key) {
      if (!hasText(current[key]) && hasText(previous[key])) merged[key] = previous[key];
    });
    return merged;
  }

  function mergeDifficulty(previous, current) {
    if (!previous || !current) return current || previous || {};
    const merged = Object.assign({}, previous, current);
    const currentStar = Number(current.starRating);
    const previousStar = Number(previous.starRating);
    // Tosu realtime frames do not carry headless difficulty metrics and are
    // serialized as a zero/empty difficulty block. Keep completed analysis
    // values for the same beatmap instead of displaying `0 SR`.
    if ((!Number.isFinite(currentStar) || currentStar <= 0) && Number.isFinite(previousStar) && previousStar > 0) {
      merged.starRating = previous.starRating;
      if (!hasText(current.starLabel) && hasText(previous.starLabel)) merged.starLabel = previous.starLabel;
    }
    ["starLabel", "unit", "starRatingProvider", "starRatingAlgorithm", "msdProvider", "lnPercent", "keys"].forEach(function (key) {
      const value = current[key];
      if ((value == null || (typeof value === "string" && value.trim() === "")) && previous[key] != null) {
        merged[key] = previous[key];
      }
    });
    // Realtime/browser frames do not carry headless analysis series. Keep the
    // latest analyzer-owned timelines for the same map instead of making the
    // graph disappear while the gameplay snapshot is refreshed.
    ["timeline", "riceTimeline", "lnTimeline"].forEach(function (key) {
      if (!hasDifficultyTimeline(current[key]) && hasDifficultyTimeline(previous[key])) {
        merged[key] = previous[key];
      }
    });
    return merged;
  }

  function hasDifficultyTimeline(timeline) {
    if (!timeline || typeof timeline !== "object") return false;
    if (Array.isArray(timeline.points)) return timeline.points.length >= 2;
    return Array.isArray(timeline.times)
      && Array.isArray(timeline.values)
      && Math.min(timeline.times.length, timeline.values.length) >= 2;
  }

  function isNativePauseCoachSnapshot(snapshot) {
    return !!(snapshot && (snapshot.nativePauseCoach === true
      || snapshot.extensions && snapshot.extensions.nativePauseCoach === true));
  }

  function realtimeProducer(snapshot) {
    if (!snapshot) return "";
    if (isNativePauseCoachSnapshot(snapshot)) return "native";
    const extensions = snapshot.extensions || {};
    return String(snapshot.realtimeProducer || extensions.realtimeProducer || "")
      .trim()
      .toLowerCase();
  }

  function isRealtimeSnapshot(snapshot) {
    if (!snapshot) return false;
    if (isNativePauseCoachSnapshot(snapshot)) return true;
    if (snapshot.pauseCoach && snapshot.pauseCoach.hasData === true) return true;
    // The browser adapter marks all Tosu live replay containers as
    // provisional, including the first id-only frame after navigation.
    // Headless analysis snapshots intentionally do not set this flag.
    return !!(snapshot.replay && snapshot.replay.isProvisional === true);
  }

  function isReplayedHeadlessSnapshot(snapshot) {
    return !!(snapshot && snapshot.extensions && snapshot.extensions.headlessReplay === true);
  }

  function selectReplay(exactReplay, realtimeReplay) {
    const exact = exactReplay || null;
    const realtime = realtimeReplay || null;
    if (!exact) return realtime || {};
    if (!realtime) return exact;
    const exactIsAuthoritative = isExactReplay(exact);
    // OverlayViewState carries exact .osr analysis and provisional native
    // telemetry in separate slots. Prefer the exact block as a whole when it
    // exists; choosing realtimeReplay first silently erased stable columns and
    // sections every time the native frame arrived.
    return exactIsAuthoritative ? exact : realtime;
  }

  function isExactReplay(replay) {
    return !!(replay
      && replay.hasData === true
      && replay.isProvisional !== true
      && String(replay.fidelity || "").toLowerCase() !== "provisional");
  }

  function mergeNativePresentationFields(nativeSnapshot, previousSnapshot) {
    if (!nativeSnapshot || !previousSnapshot) return nativeSnapshot;

    const nativeKey = beatmapKey(nativeSnapshot);
    const previousKey = beatmapKey(previousSnapshot);
    // Presentation metadata is safe to carry only across the same positive
    // beatmap identity. A native frame for another map must start a clean
    // presentation even when the old browser document is still alive.
    if (!nativeKey || nativeKey !== previousKey || generationChanged(nativeSnapshot, previousSnapshot)) return nativeSnapshot;

    const merged = Object.assign({}, nativeSnapshot);
    merged.beatmap = mergeBeatmap(previousSnapshot.beatmap, nativeSnapshot.beatmap);
    merged.difficulty = mergeDifficulty(previousSnapshot.difficulty, nativeSnapshot.difficulty);

    // Native realtime frames deliberately do not contain headless skills or
    // ranks until analysis is complete. Do not erase already-rendered values
    // for the same map while those frames continue arriving every poll.
    if ((!Array.isArray(nativeSnapshot.skills) || nativeSnapshot.skills.length === 0)
        && Array.isArray(previousSnapshot.skills) && previousSnapshot.skills.length > 0) {
      merged.skills = previousSnapshot.skills;
    }
    if ((!Array.isArray(nativeSnapshot.ranks) || nativeSnapshot.ranks.length === 0)
        && Array.isArray(previousSnapshot.ranks) && previousSnapshot.ranks.length > 0) {
      merged.ranks = previousSnapshot.ranks;
    }

    // Exact replay analysis is a separate authoritative slot. A provisional
    // native frame must not remove exact per-column/LN data already shown for
    // this map (this also covers WebView recreation before the cache replay).
    if (!isExactReplay(nativeSnapshot.replay) && isExactReplay(previousSnapshot.replay)) {
      merged.replay = previousSnapshot.replay;
    }

    return merged;
  }

  // The application now has a versioned view-state contract. Keep the
  // conversion to the renderer's existing flat block shape deliberately
  // mechanical while the remaining browser producers are migrated; no Tosu
  // parsing or producer/session decisions belong here.
  function viewStateToSnapshot(viewState) {
    const realtime = viewState && viewState.realtime || {};
    const producer = String(viewState && viewState.producer || "application").toLowerCase();
    const isNative = producer === "native" && !!(viewState && viewState.realtime);
    const gameplay = Object.assign({}, viewState && viewState.gameplay || {});
    const previousSnapshot = window.__overlayLatestAnalysisSnapshot;
    const rawBeatmap = viewState && viewState.beatmap || {};
    const currentBeatmap = Object.assign(
      { id: viewState && viewState.beatmapId || "" },
      rawBeatmap);
    const previousBeatmap = previousSnapshot && previousSnapshot.beatmap || {};
    const currentBeatmapKey = beatmapKey({ beatmap: currentBeatmap });
    const previousBeatmapKey = beatmapKey({ beatmap: previousBeatmap });
    // Native realtime frames intentionally carry only the map identity. Keep
    // presentation metadata learned by the browser adapter for that same map
    // (especially the background URL), but never carry it across a map
    // transition.
    const beatmap = producer !== "mania-tracker" && !generationChanged(viewState, previousSnapshot)
      && currentBeatmapKey && currentBeatmapKey === previousBeatmapKey
      ? mergeBeatmap(previousBeatmap, currentBeatmap)
      : currentBeatmap;
    // System.Text.Json serializes the domain enum numerically in the
    // transport view-state; the composed gameplay block already contains
    // the renderer-facing string state. Only accept a string override from a
    // future transport that explicitly opts into string enum serialization.
    if (typeof realtime.state === "string" && realtime.state) gameplay.state = realtime.state;
    if (typeof realtime.state === "string" && (realtime.state === "Playing" || realtime.state === "Paused")) gameplay.isPlaying = true;
    if (realtime.state === "Playing") gameplay.isPaused = false;
    if (realtime.state === "Paused") gameplay.isPaused = true;
    return {
      schemaVersion: 1,
      sourceId: "mania-map-analyser",
      beatmap,
      gameplay,
      difficulty: viewState && viewState.difficulty || {},
      ranks: Array.isArray(viewState && viewState.ranks) ? viewState.ranks : [],
      skills: Array.isArray(viewState && viewState.skills) ? viewState.skills : [],
      replay: selectReplay(viewState && viewState.replay, viewState && viewState.realtimeReplay),
      pauseCoach: viewState && viewState.pauseCoach || {},
      extensions: {
        nativePauseCoach: isNative,
        realtimeProducer: producer,
        viewStateVersion: viewState && viewState.version,
        beatmapGeneration: viewState && viewState.beatmapGeneration,
        analysisPending: viewState?.analysisPending === true,
      },
    };
  }

  function mergeSnapshot(snapshot) {
    // Tracker publishes a complete frame for the selected rate, including empty
    // skills and ranks while loading or when the API has no rating at that rate.
    if (realtimeProducer(snapshot) === "mania-tracker") return snapshot;

    var nativeMarker = isNativePauseCoachSnapshot(snapshot);
    if (nativeMarker) {
      window.__overlayNativePauseCoachSnapshot = snapshot;
    }
    const nativeSnapshot = window.__overlayNativePauseCoachSnapshot;
    if (nativeSnapshot && nativeSnapshot.pauseCoach && snapshot && snapshot !== nativeSnapshot) {
      const nativeKey = beatmapKey(nativeSnapshot);
      let currentKey = beatmapKey(snapshot);
      const nativePositiveKey = positiveBeatmapKey(nativeSnapshot);
      const currentPositiveKey = positiveBeatmapKey(snapshot);
      const nativeSession = String(nativeSnapshot.pauseCoach.sessionId || "").trim();
      const currentSession = String(snapshot.pauseCoach && snapshot.pauseCoach.sessionId || "").trim();
      const nativeProducer = realtimeProducer(nativeSnapshot);
      const currentProducer = realtimeProducer(snapshot);
      // sourceId identifies the analyzer, not the producer. Native C# and
      // browser adapter sessions are generated independently even though both
      // production snapshots use sourceId=mania-map-analyser. Only a newer
      // native snapshot may establish a different native attempt.
      const sessionsAreComparable = currentProducer === "native"
        && nativeProducer === "native"
        && isNativePauseCoachSnapshot(snapshot);
      const positiveDifferentBeatmap = nativePositiveKey
        && currentPositiveKey
        && nativePositiveKey !== currentPositiveKey;
      // The native stream is the ordering source for the current Tosu map.
      // Browser snapshots are produced by an independently scheduled
      // websocket/DOM pipeline and can legitimately arrive after a map
      // transition with the previous map still in their payload. Treating
      // that late browser identity as proof of a new attempt rolls the card
      // back to the old map (the visible "stuck" card failure). A browser
      // producer may enrich the native map once it catches up, but only a
      // native frame is allowed to release native authority.
      const nativeProducerChangedMap = currentProducer === "native" && positiveDifferentBeatmap;
      const positiveDifferentAttempt = nativeProducerChangedMap
        || (sessionsAreComparable && nativeSession && currentSession && nativeSession !== currentSession);
      // The native collector is authoritative for realtime coaching for the
      // current attempt. Browser frames are still useful for map metadata,
      // but must not replace native pause/gameplay/replay values for the same
      // map: the two sources use different rolling windows and alternating
      // them makes the visible card jump backwards and forwards. A positive
      // Native map/session transitions release native authority; browser
      // frames never do so while native realtime is active.
      const currentMissingBeatmapIdentity = !currentPositiveKey;
      if (positiveDifferentAttempt) {
        // A positive map/session transition releases the previous native
        // authority. The next native marker (if any) will establish it again.
        window.__overlayNativePauseCoachSnapshot = null;
      } else if (currentProducer === "browser" && positiveDifferentBeatmap) {
        // Do not let a stale browser frame replace the native map identity or
        // its realtime blocks. The next native frame establishes the new map;
        // a browser frame for that same identity can then merge metadata.
        snapshot = nativeSnapshot;
        currentKey = beatmapKey(snapshot);
      } else if (currentMissingBeatmapIdentity && currentProducer === "browser") {
        // An identity-less browser frame is not evidence that its DOM fields
        // belong to the current native map. In production this is exactly how
        // an upstream `Beatmap mode is not mania` error became the visible
        // title of an unrelated Tosu map. Keep the complete native snapshot;
        // browser enrichment is accepted only after it carries the same
        // positive beatmap identity.
        snapshot = nativeSnapshot;
        currentKey = beatmapKey(snapshot);
      } else if (currentMissingBeatmapIdentity) {
        snapshot = Object.assign({}, snapshot, {
          beatmap: mergeBeatmap(snapshot.beatmap, nativeSnapshot.beatmap),
          pauseCoach: nativeSnapshot.pauseCoach,
          replay: nativeSnapshot.replay || snapshot.replay,
          gameplay: nativeSnapshot.gameplay || snapshot.gameplay,
        });
        currentKey = beatmapKey(snapshot);
      } else if (currentProducer === "browser" && nativeSnapshot.extensions?.analysisPending &&
                 nativeKey === currentKey && nativeKey.startsWith("id:local-")) {
        // The browser DOM may still contain the previous local chart's ratings
        // even after its websocket has received the new chart ID.
        snapshot = { ...nativeSnapshot, beatmap: mergeBeatmap(nativeSnapshot.beatmap, snapshot.beatmap) };
      } else if (nativeKey && nativeKey === currentKey && !generationChanged(nativeSnapshot, snapshot)) {
        // Keep browser metadata, but retain the native rolling-window values
        // until the collector confirms a new map/attempt. This makes preview
        // and overlay presentation deterministic even though both producers
        // continue to run concurrently.
        snapshot = Object.assign({}, snapshot, {
          beatmap: mergeBeatmap(nativeSnapshot.beatmap, snapshot.beatmap),
          pauseCoach: nativeSnapshot.pauseCoach || snapshot.pauseCoach,
          replay: nativeSnapshot.replay || snapshot.replay,
          gameplay: nativeSnapshot.gameplay || snapshot.gameplay,
        });
        currentKey = beatmapKey(snapshot);
      }
    }
    const previous = window.__overlayLatestAnalysisSnapshot;
    const previousKey = beatmapKey(previous);
    const currentKey = beatmapKey(snapshot);
    const currentMissingBeatmapIdentity = !currentKey;
    // A completed headless analysis can finish after a map switch and after
    // the adapter has already published the new live map. The old result is
    // still a valid snapshot, but it is no longer the current presentation.
    // Do not let that late, non-realtime frame roll the widget back to the
    // previous map. A new live/native frame remains allowed to establish the
    // next map because it carries positive realtime evidence.
    if (previousKey && currentKey && previousKey !== currentKey
        && isRealtimeSnapshot(previous) && isReplayedHeadlessSnapshot(snapshot)) {
      return previous;
    }
    // Headless snapshots can arrive without beatmap metadata while the Tosu
    // adapter still owns the live identity. Preserve live blocks during that
    // short gap; only discard them when both snapshots identify different
    // maps.
    if (!previous || generationChanged(previous, snapshot) || (previousKey && currentKey && previousKey !== currentKey)) {
      return snapshot;
    }

    const previousRanks = Array.isArray(previous.ranks) ? previous.ranks : [];
    const currentRanks = Array.isArray(snapshot.ranks) ? snapshot.ranks : [];
    const merged = Object.assign({}, snapshot);
    merged.beatmap = mergeBeatmap(previous.beatmap, snapshot.beatmap);
    merged.difficulty = mergeDifficulty(previous.difficulty, snapshot.difficulty);
    if ((!Array.isArray(snapshot.skills) || snapshot.skills.length === 0) &&
        Array.isArray(previous.skills) && previous.skills.length > 0) {
      // Realtime Tosu frames do not include headless skill metrics. Keep the
      // completed chart while the live Pause Coach block continues updating.
      merged.skills = previous.skills;
    }
    if (previousRanks.length > 0 || currentRanks.length > 0) {
      const ranks = new Map();
      previousRanks.forEach(function (entry) {
        const id = String(entry && entry.systemId || "").toLowerCase();
        if (id) ranks.set(id, entry);
      });
      currentRanks.forEach(function (entry) {
        const id = String(entry && entry.systemId || "").toLowerCase();
        if (id && (!ranks.has(id) || rankHasValue(entry))) ranks.set(id, entry);
      });

      // Suppress stale LN DAN for maps without long notes.
      var currentLnPercent = snapshot && snapshot.difficulty ? snapshot.difficulty.lnPercent : null;
      var hasExplicitLnPercent = currentLnPercent !== null
        && currentLnPercent !== undefined
        && Number.isFinite(Number(currentLnPercent));
      // Realtime/native frames intentionally omit headless difficulty data.
      // Missing LN% is not evidence that a map has no long notes; only an
      // explicit zero may suppress a previously resolved LN DAN rank.
      if (hasExplicitLnPercent && Number(currentLnPercent) <= 0) {
        ranks.delete("ln-dan");
      }
      merged.ranks = Array.from(ranks.values());
    }

    // The adapter may publish provisional tosu telemetry before the headless
    // snapshot arrives. MMA does not know replay data, so preserve the live
    // block for the same beatmap instead of flashing it off.
    const previousReplayIsExact = previous.replay
      && previous.replay.hasData
      && previous.replay.isProvisional !== true
      && String(previous.replay.fidelity || "").toLowerCase() !== "provisional";
    const incomingReplayIsProvisional = snapshot.replay && snapshot.replay.isProvisional === true;
    if (previousReplayIsExact && incomingReplayIsProvisional) {
      // Live polling continues after an explicit .osr import. Keep the exact
      // post-play result until another exact replay is imported.
      merged.replay = previous.replay;
    } else if ((!snapshot.replay || !snapshot.replay.hasData) && previous.replay && previous.replay.hasData) {
      merged.replay = previous.replay;
    }
    // Headless/map snapshots do not own the live Pause Coach state. Preserve
    // the latest attempt diagnosis while those snapshots continue to arrive.
    if (!snapshot.pauseCoach && previous.pauseCoach) {
      merged.pauseCoach = previous.pauseCoach;
    }
    if (currentMissingBeatmapIdentity && previousKey && previousKey !== currentKey) {
      // A navigation/headless frame can briefly omit beatmap metadata while
      // the live adapter is still publishing the current attempt. Do not let
      // that partial frame reset a visible coach card to WaitingForGame or
      // erase the latest gameplay/replay values.
      if (previous.pauseCoach) merged.pauseCoach = previous.pauseCoach;
      if (previous.gameplay) merged.gameplay = previous.gameplay;
      if (previous.replay) merged.replay = previous.replay;
    }
    return merged;
  }

  function scheduleSnapshot(snapshot, force) {
    window.__overlayLatestAnalysisSnapshot = snapshot;
    const view = window.__overlayLatestViewState;
    present?.(snapshot, force, view && beatmapKey(snapshot) === beatmapKey(view) ? view : null);
  }

  function render(snapshot, force) {
    scheduleSnapshot(mergeSnapshot(snapshot), force);
  }

  window.__overlayRenderAnalysisSnapshot = render;

  function renderViewState(viewState, force) {
    if (!viewState) return;
    const schemaVersion = Number(viewState.schemaVersion);
    // Older documents did not carry a schema field. Keep accepting those
    // compatibility payloads, but never let a future contract be interpreted
    // as the current shape or replace the last valid render.
    if (Number.isFinite(schemaVersion) && schemaVersion !== OVERLAY_VIEW_STATE_SCHEMA_VERSION) {
      const message = `Unsupported overlay view-state schema version: ${schemaVersion}`;
      window.__overlayViewStateProtocolError = message;
      try {
        window.dispatchEvent(new CustomEvent("overlay:runtime-error", {
          detail: { operation: "Overlay view-state protocol", message: message },
        }));
      } catch (exception) {
        console.error(message, exception);
      }
      return;
    }
    const epoch = String(viewState.presentationEpoch || "");
    const previousEpoch = String(window.__overlayPresentationEpoch || "");
    if (epoch && epoch !== previousEpoch) {
      // A fullscreen document may outlive the native process. Versions restart
      // per process, so discard old renderer/native authority before applying
      // a new epoch.
      window.__overlayLatestViewStateVersion = undefined;
      window.__overlayLatestViewState = undefined;
      window.__overlayNativePauseCoachSnapshot = null;
    }
    if (epoch) window.__overlayPresentationEpoch = epoch;
    const version = Number(viewState.version);
    const latestVersion = Number(window.__overlayLatestViewStateVersion);
    if (!force && Number.isFinite(version) && Number.isFinite(latestVersion) && version < latestVersion) {
      return;
    }
    if (Number.isFinite(version)) window.__overlayLatestViewStateVersion = version;
    window.__overlayLatestViewState = viewState;
    const presentation = viewState.presentation || {};
    if (document.documentElement && document.documentElement.classList) {
      document.documentElement.classList.toggle(
        "launcher-osu-minimized",
        presentation.osuWindowMinimized === true);
    }
    const snapshot = viewStateToSnapshot(viewState);
    if (String(viewState.producer || "").toLowerCase() === "native" && viewState.realtime) {
      const previousSnapshot = window.__overlayLatestAnalysisSnapshot;
      const reconciledSnapshot = mergeNativePresentationFields(snapshot, previousSnapshot);
      // The application composer has already reconciled beatmap, difficulty,
      // replay, and Pause Coach slots. Reconcile only incomplete presentation
      // fields from the same-map previous frame; native gameplay/Pause Coach
      // values remain authoritative and are never taken from the browser.
      window.__overlayNativePauseCoachSnapshot = reconciledSnapshot;
      scheduleSnapshot(reconciledSnapshot, force);
      return;
    }
    render(snapshot, force);
  }

  window.__overlayRenderViewState = renderViewState;

  window.addEventListener("analysis:snapshot", function (event) {
    if (event && event.detail) render(event.detail);
  });

  window.addEventListener("overlay:view-state", function (event) {
    if (event && event.detail) renderViewState(event.detail);
  });

  window.__overlaySnapshotStream = {
    beatmapKey, rankHasValue, hasText, backgroundUrlFor,
    setRenderer(renderer) {
      present = renderer;
      if (window.__overlayLatestAnalysisSnapshot) scheduleSnapshot(window.__overlayLatestAnalysisSnapshot, true);
    }
  };
})();

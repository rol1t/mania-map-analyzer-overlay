(function () {
  "use strict";

  const OVERLAY_VIEW_STATE_SCHEMA_VERSION = 1;

  if (window.__overlaySnapshotRendererBound) {
    if (window.__overlayLatestAnalysisSnapshot && typeof window.__overlayRenderAnalysisSnapshot === "function") {
      // A preset change can replace the host DOM while keeping this runtime
      // alive. Force one render in that case even when the data signature is
      // unchanged.
      window.__overlayRenderAnalysisSnapshot(window.__overlayLatestAnalysisSnapshot, true);
    }
    return;
  }
  window.__overlaySnapshotRendererBound = true;

  function byId(id) {
    return document.getElementById(id);
  }

  function text(id, value, fallback) {
    const element = byId(id);
    if (!element) return;
    const next = String(value == null || value === "" ? fallback : value);
    if (element.textContent !== next) element.textContent = next;
  }

  function formatNumber(value, maximumFractionDigits) {
    const number = Number(value);
    if (!Number.isFinite(number)) return "";
    return number.toFixed(maximumFractionDigits).replace(/\.0+$|(?<=\.\d)0+$/g, "");
  }

  function formatAccuracyPercentage(value) {
    const number = Number(value);
    if (!Number.isFinite(number)) return "";
    // Native realtime snapshots use the canonical 0..1 fraction while some
    // adapter/replay snapshots already contain a 0..100 percentage.
    const percentage = Math.abs(number) <= 1.000001 ? number * 100 : number;
    return formatNumber(percentage, 2) + "%";
  }

  function rank(snapshot, systemId) {
    return (snapshot.ranks || []).find(function (entry) {
      return String(entry.systemId || "").toLowerCase() === systemId;
    });
  }

  function beatmapKey(snapshot) {
    const beatmap = snapshot && snapshot.beatmap || {};
    const id = String(beatmap.id || "").trim().toLowerCase();
    if (id) return `id:${id}`;
    const setId = String(beatmap.setId || "").trim().toLowerCase();
    const version = String(beatmap.version || "").trim().toLowerCase();
    if (setId) return `set:${setId}|${version}`;
    const values = [beatmap.artist, beatmap.title, beatmap.version]
      .map(function (value) { return String(value || "").trim().toLowerCase(); });
    return values.some(Boolean) ? values.join("|") : "";
  }

  function positiveBeatmapKey(snapshot) {
    const beatmap = snapshot && snapshot.beatmap || {};
    const id = String(beatmap.id || "").trim().toLowerCase();
    if (id) return `id:${id}`;
    const setId = String(beatmap.setId || "").trim().toLowerCase();
    const version = String(beatmap.version || "").trim().toLowerCase();
    return setId ? `set:${setId}|${version}` : "";
  }

  function rankHasValue(entry) {
    const value = String(entry && entry.value || "").trim();
    return value !== "" && value !== "—" && value !== "-";
  }

  const DAN_TIER_SUFFIXES = Object.freeze({
    low: "--",
    "mid/low": "-",
    mid: "",
    "mid/high": "+",
    high: "++",
  });

  const REFORM_BADGE_GLYPHS = Object.freeze({
    alpha: "α",
    beta: "β",
    gamma: "γ",
    delta: "δ",
    epsilon: "ε",
    zeta: "ζ",
    eta: "η",
    theta: "θ",
    iota: "ι",
    kappa: "κ",
  });

  function primaryDanSystemId(snapshot, rc, ln) {
    if (rc && rc.isPrimary === true) return "rc-dan";
    if (ln && ln.isPrimary === true) return "ln-dan";

    const rcHas = rankHasValue(rc);
    const lnHas = rankHasValue(ln);
    if (!rcHas) return lnHas ? "ln-dan" : "";
    if (!lnHas) return "rc-dan";

    // Compatibility snapshots predate RankEstimate.isPrimary. Derive the
    // same chart identity line used by the Application converter so an old
    // browser producer cannot make both ladders look authoritative.
    const difficulty = snapshot && snapshot.difficulty || {};
    const lnPercent = Number(difficulty.lnPercent);
    const keyCount = Number(difficulty.keys);
    const threshold = keyCount === 7 ? 37.5 : 45;
    return Number.isFinite(lnPercent) && lnPercent >= threshold
      ? "ln-dan"
      : "rc-dan";
  }

  function danBadgeDescriptor(entry, family, keyCount) {
    const raw = String(entry && entry.value || "").trim();
    if (!rankHasValue(entry)) return null;

    const boundary = raw.match(/^([<>])\s*/);
    const tierMatch = raw.match(/\s+(mid\/high|mid\/low|low|mid|high)$/i);
    let tier = boundary
      ? (boundary[1] === ">" ? "++" : "--")
      : (tierMatch ? DAN_TIER_SUFFIXES[tierMatch[1].toLowerCase()] : "");
    if (!tier) tier = raw.match(/([+-]{1,2})$/)?.[1] || "";

    const body = raw
      .replace(/^[<>]\s*/, "")
      .replace(/\s+(?:mid\/high|mid\/low|low|mid|high)$/i, "")
      .replace(/[+-]{1,2}$/, "")
      .trim();
    let label = "";

    if (family === "ln") {
      const lnMatch = body.match(/\bLN\s+([A-Za-z]+|\d+)/i);
      label = lnMatch ? lnMatch[1] : body.replace(/^LN\s*/i, "").trim();
    } else {
      const regularMatch = body.match(/^(?:Reform|Regular)\s+([A-Za-z]+|\d+)/i);
      label = regularMatch ? regularMatch[1] : body.split(/\s+/)[0];
    }

    const normalized = label.toLowerCase();
    let glyph = keyCount === 4 && family === "rc" && REFORM_BADGE_GLYPHS[normalized]
      ? REFORM_BADGE_GLYPHS[normalized]
      : label;
    if (!/^\d{1,2}$/.test(glyph) && glyph.length > 2) {
      glyph = glyph.slice(0, 2).toUpperCase();
    }

    return {
      glyph: glyph || (family === "ln" ? "LN" : "RC"),
      assetLabel: normalized,
      displayLabel: /^\d{1,2}$/.test(glyph) && /^(?:(?:Reform|Regular|LN)\s+)?\d{1,2}$/i.test(body) ? "" : body,
      tier,
      title: raw,
    };
  }

  function danAssetKeys(label, family, keyCount) {
    if (!label) return [];
    const prefix = family === "ln" ? "ln-" : "";
    if (keyCount === 7) return [`7k/${prefix}${label}.svg`];
    if (keyCount === 6) return [`6k/${prefix}${label}.svg`];
    if (keyCount !== 4) return [];
    if (family === "ln") return [`ln/${label}.svg`];
    return [`reform/${label}.svg`, `reform/${label}.webp`];
  }

  function resolveDanAsset(label, family, keyCount) {
    const assets = window.__overlayDanAssets || {};
    for (const key of danAssetKeys(label, family, keyCount)) {
      const dataUri = assets[key];
      if (typeof dataUri === "string" && dataUri.startsWith("data:image/")) {
        return { key, dataUri };
      }
    }
    return null;
  }

  function applyDanAsset(value, asset) {
    if (!value) return;
    if (value.classList && typeof value.classList.toggle === "function") {
      value.classList.toggle("has-dan-image", Boolean(asset));
    }
    if (value.style && typeof value.style.setProperty === "function") {
      if (asset) value.style.setProperty("--overlay-dan-image", `url("${asset.dataUri}")`);
      else if (typeof value.style.removeProperty === "function") value.style.removeProperty("--overlay-dan-image");
    }
    if (asset && typeof value.setAttribute === "function") {
      value.setAttribute("data-dan-image", asset.key);
    } else if (typeof value.removeAttribute === "function") {
      value.removeAttribute("data-dan-image");
    }
  }

  function renderDanSummaryVisual(snapshot, family, entry, isPrimary) {
    const card = byId(`overlay-summary-${family}-dan-card`);
    const value = byId(`overlay-summary-${family}-dan`);
    const difficulty = snapshot && snapshot.difficulty || {};
    const descriptor = danBadgeDescriptor(entry, family, Number(difficulty.keys));

    if (card) {
      card.classList.toggle("is-dan-primary", Boolean(descriptor && isPrimary));
      card.classList.toggle("is-dan-reference", Boolean(descriptor && !isPrimary));
      card.setAttribute("data-dan-role", descriptor ? (isPrimary ? "primary" : "reference") : "unavailable");
    }
    if (!value) return;
    if (!descriptor) {
      applyDanAsset(value, null);
      if (value.textContent !== "—") value.textContent = "—";
      value.removeAttribute("data-dan-badge");
      value.removeAttribute("data-dan-tier");
      value.removeAttribute("data-dan-family");
      value.removeAttribute("title");
      value.removeAttribute("aria-label");
      return;
    }

    const asset = resolveDanAsset(descriptor.assetLabel, family, Number(difficulty.keys));
    applyDanAsset(value, asset);

    const compact = document.documentElement.classList.contains("overlay-layout-mania-tracker-like");
    const displayLabel = compact ? descriptor.displayLabel.replace(/^(?:Reform|Regular|LN)\s+/i, "") : descriptor.displayLabel;
    if (value.textContent !== displayLabel) value.textContent = displayLabel;
    value.setAttribute("data-dan-badge", descriptor.glyph);
    value.setAttribute("data-dan-tier", descriptor.tier);
    value.setAttribute("data-dan-family", family);
    value.setAttribute("title", `${descriptor.title} · ${isPrimary ? "primary chart ladder" : "reference estimate"}`);
    value.setAttribute("aria-label", descriptor.title);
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
    ["starLabel", "unit", "starRatingProvider", "starRatingAlgorithm", "lnPercent", "keys"].forEach(function (key) {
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

  function beatmapStatus(beatmap) {
    const source = beatmap || {};
    const hasMetadata = [source.artist, source.title, source.version, source.mapper].some(hasText);
    if (hasMetadata) {
      const artist = hasText(source.artist) ? String(source.artist).trim() : "Unknown Artist";
      const title = hasText(source.title) ? String(source.title).trim() : "Unknown Title";
      const version = hasText(source.version) ? String(source.version).trim() : "Unknown Difficulty";
      const mapper = hasText(source.mapper) ? String(source.mapper).trim() : "Unknown Mapper";
      return `${artist} - ${title} [${version}] // ${mapper}`;
    }

    const id = String(source.id || "").trim();
    return id ? `Beatmap ${id}` : "Waiting for beatmap data...";
  }

  function renderBeatmapStatus(beatmap) {
    const element = byId("status");
    if (!element) return;

    const next = beatmapStatus(beatmap);
    if (element.textContent !== next) element.textContent = next;

    // The upstream analyser owns this node in the source document and marks
    // it as `error` when a transient/non-mania carousel file is parsed. Once
    // an application view-state is being rendered, presentation is native-
    // authoritative: remove that legacy state together with its marquee
    // styles so an old error cannot remain attached to a newer map id.
    element.className = "status ok";
    if (element.style && typeof element.style.removeProperty === "function") {
      element.style.removeProperty("--status-marquee-distance");
      element.style.removeProperty("--status-marquee-duration");
    }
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
    if (!nativeKey || !previousKey || nativeKey !== previousKey) return nativeSnapshot;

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
    const beatmap = producer !== "mania-tracker" && currentBeatmapKey && currentBeatmapKey === previousBeatmapKey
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
      const nativeId = String(nativeSnapshot.beatmap && nativeSnapshot.beatmap.id || "").trim().toLowerCase();
      const currentId = String(snapshot.beatmap && snapshot.beatmap.id || "").trim().toLowerCase();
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
      } else if ((nativeKey && currentKey && nativeKey === currentKey) ||
                 (nativeId && currentId && nativeId === currentId)) {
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
    if (!previous || (previousKey && currentKey && previousKey !== currentKey)) {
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

  function renderSummary(snapshot) {
    const difficulty = snapshot.difficulty || {};
    const beatmap = snapshot.beatmap || {};
    const rc = rank(snapshot, "rc-dan") || {};
    const ln = rank(snapshot, "ln-dan") || {};

    const star = difficulty.starLabel || (difficulty.starRating > 0 ? formatNumber(difficulty.starRating, 2) : "—");
    const unit = difficulty.unit || "SR";
    const starWithUnit = star === "—" ? star : (star.trim().toLowerCase().endsWith(unit.toLowerCase()) ? star : `${star} ${unit}`);
    text("overlay-summary-star", starWithUnit, "—");
    const msd = byId("overlay-summary-msd");
    const overall = (snapshot.skills || []).find(isOverallSkill);
    const overallValue = Number.isFinite(overall?.value) ? formatNumber(overall.value, 2) : null;
    const msdProvider = difficulty.msdProvider || "MinaCalc";
    text("overlay-summary-overall", overallValue, "—");
    text("overlay-summary-overall-method", overallValue === null ? "" : msdProvider, "");
    text("overlay-summary-overall-caption", window.__overlayHostConfig?.overallMsdLabel || "Overall MSD", "");
    if (msd) {
      msd.hidden = overallValue === null;
      text("overlay-summary-msd", msd.hidden ? "" : `${overallValue} MSD · ${msdProvider}`, "");
    }
    renderPlayResult(snapshot);

    const provider = formatStarRatingProvider(difficulty.starRatingProvider || snapshot.sourceId);
    const algorithm = hasText(difficulty.starRatingAlgorithm)
      ? String(difficulty.starRatingAlgorithm).trim()
      : "—";
    const methodElement = byId("overlay-summary-star-method");
    const officialLazerStars = difficulty.starRatingProvider === "osu!lazer";
    text("overlay-summary-star-caption", officialLazerStars ? "Star rating" : "Est. star rating", "");
    text("overlay-summary-star-method", algorithm, "—");
    if (methodElement && typeof methodElement.setAttribute === "function") {
      methodElement.setAttribute(
        "title",
        officialLazerStars ? "Star rating reported by osu!lazer." : algorithm === "—"
          ? `Unofficial estimate from ${provider || "a third-party analyzer"}. The analyzer did not report its algorithm. This is not osu!'s official star rating.`
          : `Unofficial estimate. ${provider || "Third-party analyzer"} algorithm: ${algorithm}. This is not osu!'s official star rating.`);
    }

    const lnValue = difficulty.lnPercent == null ? Number.NaN : Number(difficulty.lnPercent);
    const lnLabel = Number.isFinite(lnValue) ? `${formatNumber(lnValue, 1)}%` : "—";
    const keyCount = difficulty.keys == null ? Number.NaN : Number(difficulty.keys);
    const keys = Number.isFinite(keyCount) ? String(difficulty.keys) : "—";
    text("overlay-summary-star-meta", `LN%: ${lnLabel} · Keys: ${keys}`, "LN — · Keys —");
    text("overlay-summary-bpm", beatmap.bpmLabel, "—");
    text("overlay-summary-set", beatmap.setId, "—");
    text("overlay-summary-map", beatmap.id, "—");
    const rcNumericValue = rc.numericValue == null ? Number.NaN : Number(rc.numericValue);
    text("overlay-summary-rc-dan-value",
      Number.isFinite(rcNumericValue) ? `≈ ${rcNumericValue.toFixed(2)}` : "",
      "");
    text("overlay-summary-ln-dan-value", "", "");
    const primaryDan = primaryDanSystemId(snapshot, rc, ln);
    renderDanSummaryVisual(snapshot, "rc", rc, primaryDan === "rc-dan");
    renderDanSummaryVisual(snapshot, "ln", ln, primaryDan === "ln-dan");

    text("overlay-comp-mapper", beatmap.mapper ? `Mapped by ${beatmap.mapper}` : "Mapper —", "Mapper —");
    text("overlay-comp-version", beatmap.version ? ` · [${beatmap.version}]` : "", "");
    text("overlay-comp-rate", Number.isFinite(difficulty.chartRate) ? ` · ${formatNumber(difficulty.chartRate, 2)}×` : "", "");

    const backgroundUrl = backgroundUrlFor(beatmap);
    if (backgroundUrl) {
      const safeUrl = backgroundUrl.replace(/"/g, "\\\"");
      document.documentElement.style.setProperty("--overlay-comp-cover", `url("${safeUrl}")`);
    } else {
      document.documentElement.style.removeProperty("--overlay-comp-cover");
    }
  }

  function renderPlayResult(snapshot) {
    const panel = byId("overlay-play-result");
    if (!panel) return;
    const state = String(snapshot.gameplay?.state || "").toLowerCase().replace(/[^a-z]/g, "");
    const { performanceAccuracy, performanceMsd, performanceProvider, performanceRate,
      performanceDan, performanceAccuracyTimeline } = snapshot.difficulty || {};
    const rated = Number.isFinite(performanceMsd) && performanceMsd > 0;
    const hasAccuracy = Number.isFinite(performanceAccuracy);
    const onResults = ["result", "results", "resultscreen", "ranking"].includes(state);
    panel.hidden = !rated && !(onResults && hasAccuracy);
    if (panel.hidden) return;

    const labels = window.__overlayHostConfig?.resultLabels || {};
    const compact = document.documentElement.classList.contains("overlay-layout-mania-tracker-like");
    const details = [];
    if (hasAccuracy) details.push(formatNumber(performanceAccuracy * 100, 2) + "%");
    if (Number.isFinite(performanceRate)) details.push(formatNumber(performanceRate, 2) + "×");
    if (rated && performanceProvider) details.push(performanceProvider);
    const latest = compact ? labels.latestCompact || "Last play" : labels.latest || "Last play MSD";
    text("overlay-play-result-label", rated ? latest : labels.label || "Play MSD", "");
    text("overlay-play-result-value", rated ? `${formatNumber(performanceMsd, 2)} MSD` : labels.unavailable || "Unavailable", "");
    const detailText = details.join(" · ");
    text("overlay-play-result-details", detailText, "");
    byId("overlay-play-result-details")?.setAttribute("title", detailText);

    const dan = byId("overlay-play-dan");
    if (dan) {
      dan.hidden = !performanceDan?.value;
      const danText = dan.hidden ? "" : `≈ ${performanceDan.value}`;
      text("overlay-play-dan-label", compact ? "DAN" : labels.dan || "Play DAN", "");
      text("overlay-play-dan-value", danText, "");
      byId("overlay-play-dan-value")?.setAttribute("title", danText);
    }

    renderPlayAccuracy(performanceAccuracyTimeline, labels.accuracyTimeline || "Accuracy over time");
  }

  function renderPlayAccuracy(timeline, label) {
    const graph = byId("overlay-play-accuracy");
    if (!graph) return;
    const points = Array.isArray(timeline) ? timeline.filter(point =>
      Number.isFinite(point?.timeMs) && point.timeMs >= 0 && Number.isFinite(point.accuracy) &&
      point.accuracy >= 0 && point.accuracy <= 1) : [];
    const end = points.at(-1)?.timeMs || 0;
    graph.hidden = points.length < 2 || end <= 0;
    if (graph.hidden) return;

    const minimum = Math.min(...points.map(point => point.accuracy));
    const floor = Math.min(0.95, Math.floor((minimum + 1e-9) * 20) / 20);
    const coordinates = points.map(point => [
      (500 * point.timeMs / end).toFixed(1),
      (1 + 58 * (1 - point.accuracy) / (1 - floor)).toFixed(1),
    ]);
    byId("overlay-play-accuracy-line")?.setAttribute("points", coordinates.map(point => point.join(",")).join(" "));
    const firstX = coordinates[0][0];
    const path = `M${coordinates.map(point => point.join(",")).join(" L")} L500,60 L${firstX},60 Z`;
    byId("overlay-play-accuracy-area")?.setAttribute("d", path);
    text("overlay-play-accuracy-label", label, "");
    text("overlay-play-accuracy-floor", `${Math.round(floor * 100)}%`, "");
    text("overlay-play-accuracy-end", formatTimelineTime(end), "0:00");
  }

  function formatStarRatingProvider(value) {
    const normalized = String(value || "").trim().toLowerCase();
    if (!normalized) return "";
    if (normalized.includes("mania-map-analyser") || normalized.includes("mania-map-analyzer")) return "MMA";
    if (normalized === "headless" || normalized === "headless-single") return "Analyzer";
    return String(value).trim();
  }

  function readStarRating(difficulty) {
    const direct = Number(difficulty && difficulty.starRating);
    if (Number.isFinite(direct) && direct > 0) return direct;

    // A few compatibility snapshots only carry the formatted label. Keep the
    // value colour useful for those snapshots without changing the numeric
    // application contract.
    const label = String(difficulty && difficulty.starLabel || "");
    const match = label.match(/-?\d+(?:[.,]\d+)?/);
    const parsed = match ? Number(match[0].replace(",", ".")) : Number.NaN;
    return Number.isFinite(parsed) && parsed > 0 ? parsed : null;
  }

  const STAR_RATING_COLOR_STOPS = Object.freeze([
    { rating: 0.1, color: [66, 144, 251] },
    { rating: 1.25, color: [79, 192, 255] },
    { rating: 2, color: [79, 255, 213] },
    { rating: 2.5, color: [124, 255, 79] },
    { rating: 3.3, color: [246, 240, 92] },
    { rating: 4.2, color: [255, 128, 104] },
    { rating: 4.9, color: [255, 78, 111] },
    { rating: 5.8, color: [198, 69, 184] },
    { rating: 6.7, color: [101, 99, 222] },
    { rating: 7.7, color: [24, 21, 142] },
    { rating: 9, color: [0, 0, 0] },
  ]);

  function interpolateStarRatingChannel(start, end, progress) {
    const gamma = 2.2;
    return Math.round(Math.pow(
      ((1 - progress) * Math.pow(start, gamma)) + (progress * Math.pow(end, gamma)),
      1 / gamma));
  }

  function starRatingRelativeLuminance(channels) {
    const linear = channels.map(function (channel) {
      const value = channel / 255;
      return value <= 0.04045
        ? value / 12.92
        : Math.pow((value + 0.055) / 1.055, 2.4);
    });
    return (0.2126 * linear[0]) + (0.7152 * linear[1]) + (0.0722 * linear[2]);
  }

  function sampleStarRatingColor(starRating) {
    if (!Number.isFinite(starRating) || starRating <= 0) return null;
    if (starRating < STAR_RATING_COLOR_STOPS[0].rating) {
      return { color: "rgb(170, 170, 170)", glow: "rgba(170, 170, 170, .42)" };
    }
    let right = STAR_RATING_COLOR_STOPS[STAR_RATING_COLOR_STOPS.length - 1];
    for (let index = 1; index < STAR_RATING_COLOR_STOPS.length; index += 1) {
      if (starRating <= STAR_RATING_COLOR_STOPS[index].rating) {
        right = STAR_RATING_COLOR_STOPS[index];
        break;
      }
    }
    const rightIndex = STAR_RATING_COLOR_STOPS.indexOf(right);
    const left = STAR_RATING_COLOR_STOPS[Math.max(0, rightIndex - 1)];
    const span = Math.max(0.01, right.rating - left.rating);
    const progress = Math.max(0, Math.min(1, (starRating - left.rating) / span));
    const channels = left.color.map(function (channel, index) {
      return interpolateStarRatingChannel(channel, right.color[index], progress);
    });
    const needsLightOutline = starRatingRelativeLuminance(channels) < 0.12;
    return {
      color: `rgb(${channels[0]}, ${channels[1]}, ${channels[2]})`,
      glow: needsLightOutline
        ? "rgba(126, 137, 255, .72)"
        : `rgba(${channels[0]}, ${channels[1]}, ${channels[2]}, .42)`,
      needsLightOutline,
    };
  }

  function updateStarRatingColor(element, starRating) {
    if (!element) return;
    const sample = sampleStarRatingColor(starRating);
    if (element.style && typeof element.style.setProperty === "function") {
      if (sample) {
        element.style.setProperty("--overlay-star-rating-color", sample.color);
        element.style.setProperty("--overlay-star-rating-glow", sample.glow);
      } else if (typeof element.style.removeProperty === "function") {
        element.style.removeProperty("--overlay-star-rating-color");
        element.style.removeProperty("--overlay-star-rating-glow");
      }
    }
    if (typeof element.setAttribute !== "function") return;
    if (sample) {
      element.setAttribute("data-star-rating-color", sample.color);
      if (sample.needsLightOutline) {
        element.setAttribute("data-star-rating-contrast", "light-outline");
      } else if (typeof element.removeAttribute === "function") {
        element.removeAttribute("data-star-rating-contrast");
      }
    } else if (typeof element.removeAttribute === "function") {
      element.removeAttribute("data-star-rating-color");
      element.removeAttribute("data-star-rating-contrast");
    }
  }

  function renderStarRatingColor(snapshot) {
    const difficulty = snapshot && snapshot.difficulty || {};
    const starRating = readStarRating(difficulty);
    updateStarRatingColor(byId("overlay-summary-star"), starRating);
    updateStarRatingColor(byId("rework-star"), starRating);
  }

  function isOverallSkill(skill) {
    const id = String(skill && skill.id || "").trim().toLowerCase();
    const label = String(skill && skill.label || "").trim().toLowerCase();
    return id === "skills.overall" || id === "overall" || label === "overall";
  }

  function skillValueLabel(skill, normalized) {
    const value = skill?.value == null || skill.value === "" ? Number.NaN : Number(skill.value);
    if (Number.isFinite(value)) return formatNumber(value, 2);
    if (hasText(skill && skill.valueLabel)) return String(skill.valueLabel).trim();
    return `${Math.round(normalized)}%`;
  }

  function renderRadarOverall(chart, skill) {
    if (!skill) return;
    const value = skill.value == null ? Number.NaN : Number(skill.value);
    const displayValue = Number.isFinite(value)
      ? formatNumber(value, 2)
      : (hasText(skill.valueLabel) ? String(skill.valueLabel).trim() : "—");
    const card = document.createElement("div");
    card.className = "overlay-comp-radar-overall";
    card.setAttribute("aria-label", `Overall ${displayValue} MSD`);

    const label = document.createElement("span");
    label.className = "overlay-comp-radar-overall-label";
    label.textContent = "Overall";
    const valueNode = document.createElement("strong");
    valueNode.className = "overlay-comp-radar-overall-value";
    valueNode.textContent = displayValue;
    const unit = document.createElement("small");
    unit.className = "overlay-comp-radar-overall-unit";
    unit.textContent = "MSD";

    card.appendChild(label);
    card.appendChild(valueNode);
    card.appendChild(unit);
    chart.appendChild(card);
  }

  function renderSkillRadar(chart, skills, overallSkill, rootStyle) {
    const namespace = "http://www.w3.org/2000/svg";
    const width = 500;
    const height = 390;
    const centerX = width / 2;
    const centerY = 195;
    const radius = 137;
    const count = skills.length;
    const normalizedValues = skills.map(function (skill) {
      return Math.max(0, Math.min(100, Number(skill.normalizedValue) || 0));
    });
    const peakValue = Math.max(0, ...normalizedValues);
    const displayRatio = function (index) {
      const value = normalizedValues[index];
      if (value <= 0 || peakValue <= 0) return 0.04;
      // The skill contract carries absolute analyzer values. On low-star maps
      // those values occupy only a few percent of the radius, making the
      // profile unreadable. Scale geometry to the strongest skill while
      // keeping the original values in labels. A small non-zero floor keeps
      // weak axes visible without turning missing/zero data into a strength.
      return Math.min(1, 0.22 + 0.78 * value / peakValue);
    };
    const pointAt = function (index, distance) {
      const angle = -Math.PI / 2 + index * Math.PI * 2 / count;
      return {
        x: centerX + Math.cos(angle) * distance,
        y: centerY + Math.sin(angle) * distance,
      };
    };
    const points = function (distanceForIndex) {
      return skills.map(function (_, index) {
        const point = pointAt(index, distanceForIndex(index));
        return `${point.x.toFixed(1)},${point.y.toFixed(1)}`;
      }).join(" ");
    };
    const svgNode = function (name, className) {
      const node = document.createElementNS(namespace, name);
      if (className) node.setAttribute("class", className);
      return node;
    };

    const svg = svgNode("svg", "overlay-comp-radar");
    svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
    svg.setAttribute("role", "img");
    svg.setAttribute("aria-label", "Map skill profile");
    svg.setAttribute("data-radar-scale", "relative-peak");
    svg.setAttribute("data-radar-peak", peakValue.toFixed(2));

    [0.25, 0.5, 0.75, 1].forEach(function (ring) {
      const polygon = svgNode("polygon", "overlay-comp-radar-grid");
      polygon.setAttribute("points", points(function () { return radius * ring; }));
      svg.appendChild(polygon);
    });

    skills.forEach(function (_, index) {
      const edge = pointAt(index, radius);
      const spoke = svgNode("line", "overlay-comp-radar-spoke");
      spoke.setAttribute("x1", String(centerX));
      spoke.setAttribute("y1", String(centerY));
      spoke.setAttribute("x2", edge.x.toFixed(1));
      spoke.setAttribute("y2", edge.y.toFixed(1));
      svg.appendChild(spoke);
    });

    const area = svgNode("polygon", "overlay-comp-radar-area");
    area.setAttribute("points", points(function (index) {
      return radius * displayRatio(index);
    }));
    svg.appendChild(area);

    skills.forEach(function (skill, index) {
      const angle = -Math.PI / 2 + index * Math.PI * 2 / count;
      const normalized = normalizedValues[index];
      const dataPoint = pointAt(index, radius * displayRatio(index));
      const dot = svgNode("circle", "overlay-comp-radar-point");
      dot.setAttribute("cx", dataPoint.x.toFixed(1));
      dot.setAttribute("cy", dataPoint.y.toFixed(1));
      dot.setAttribute("r", "4.5");
      dot.style.setProperty("--overlay-color", rootStyle.getPropertyValue(`--overlay-comp-color-${index + 1}`).trim() || "#9b6cff");
      svg.appendChild(dot);

      const labelPoint = pointAt(index, radius + 24);
      const label = svgNode("text", "overlay-comp-radar-label");
      label.setAttribute("x", labelPoint.x.toFixed(1));
      label.setAttribute("y", labelPoint.y.toFixed(1));
      label.setAttribute("text-anchor", Math.abs(labelPoint.x - centerX) < 8 ? "middle" : labelPoint.x < centerX ? "end" : "start");
      label.setAttribute("dominant-baseline", "middle");
      label.setAttribute("data-radar-skill", String(skill.id || skill.label || index));
      label.textContent = skill.label || "—";
      svg.appendChild(label);

      const value = svgNode("text", "overlay-comp-radar-value");
      // A radial offset barely changes Y for the near-horizontal Handstream
      // and Chordjack axes, so their name and number occupied the same line.
      // Stack lateral values below their labels; retain radial placement for
      // the top/bottom axes where it gives the clearest separation.
      const lateralAxis = Math.abs(Math.sin(angle)) < 0.45;
      const valuePoint = lateralAxis
        ? { x: labelPoint.x, y: labelPoint.y + 21 }
        : pointAt(index, radius + 44);
      value.setAttribute("x", valuePoint.x.toFixed(1));
      value.setAttribute("y", valuePoint.y.toFixed(1));
      value.setAttribute("text-anchor", Math.abs(valuePoint.x - centerX) < 8 ? "middle" : valuePoint.x < centerX ? "end" : "start");
      value.setAttribute("dominant-baseline", "middle");
      value.setAttribute("data-radar-skill", String(skill.id || skill.label || index));
      value.textContent = skillValueLabel(skill, normalized);
      svg.appendChild(value);
    });

    renderRadarOverall(chart, overallSkill);
    chart.appendChild(svg);
  }

  function renderSkills(snapshot) {
    const chart = byId("overlay-comp-chart");
    if (!chart) return;

    const skills = Array.isArray(snapshot.skills) ? snapshot.skills : [];
    chart.textContent = "";
    const rootStyle = getComputedStyle(document.documentElement);
    const layout = document.documentElement.classList;

    if (layout.contains("overlay-layout-companella-radar")) {
      const overallSkill = skills.find(isOverallSkill) || null;
      const radarSkills = skills.slice(0, 8).filter(function (skill) { return !isOverallSkill(skill); });
      chart.hidden = skills.length === 0;
      chart.style.setProperty("--overlay-comp-count", String(Math.max(1, radarSkills.length)));
      renderSkillRadar(chart, radarSkills, overallSkill, rootStyle);
      return;
    }

    const horizontal = layout.contains("overlay-layout-mania-tracker-like");
    const rows = skills.map(function (skill, index) {
      const normalized = Math.max(0, Math.min(100, Number(skill.normalizedValue) || 0));
      const value = skill.value == null || skill.value === "" ? Number.NaN : Number(skill.value);
      return { skill, index, normalized, value };
    }).filter(row => !horizontal || !isOverallSkill(row.skill)).sort(function (left, right) {
      if (Number.isFinite(left.value) && Number.isFinite(right.value)) return right.value - left.value;
      if (Number.isFinite(left.value)) return -1;
      if (Number.isFinite(right.value)) return 1;
      return right.normalized - left.normalized;
    }).slice(0, 8);
    chart.hidden = rows.length === 0;
    chart.style.setProperty("--overlay-comp-count", String(Math.max(1, rows.length)));

    const peak = Math.max(0, ...rows.map(row => Number.isFinite(row.value) ? row.value : row.normalized));
    rows.forEach(function ({ skill, index, normalized, value }) {
      const color = rootStyle.getPropertyValue(`--overlay-comp-color-${index % 8 + 1}`).trim() || "#69ced1";
      const displayValue = horizontal ? skillValueLabel(skill, normalized) :
        Number.isFinite(value) ? formatNumber(value, 2) : `${Math.round(normalized)}%`;

      const column = document.createElement("div");
      column.className = "overlay-comp-column";

      const box = document.createElement("div");
      box.className = "overlay-comp-barbox";

      const bar = document.createElement("div");
      bar.className = "overlay-comp-bar";
      const magnitude = Number.isFinite(value) ? value : normalized;
      const barSize = horizontal ? Math.max(0, magnitude) * 100 / (peak || 1) : Math.max(2, Math.min(100, magnitude));
      bar.style.setProperty("--overlay-value", `${barSize}%`);
      bar.style.setProperty("--overlay-color", color);

      const number = document.createElement("div");
      number.className = "overlay-comp-number" + (!horizontal && barSize < 24 ? " overlay-comp-number-outside" : "");
      number.textContent = displayValue;
      number.title = displayValue;
      box.appendChild(bar);

      const label = document.createElement("div");
      label.className = "overlay-comp-label";
      label.textContent = skill.label || "—";

      if (horizontal) {
        column.appendChild(label);
        column.appendChild(box);
        column.appendChild(number);
      } else {
        bar.appendChild(number);
        column.appendChild(box);
        column.appendChild(label);
      }

      chart.appendChild(column);
    });
  }

  function readDifficultyTimeline(snapshot, series) {
    const difficulty = snapshot && snapshot.difficulty;
    if (!difficulty) return [];
    const timeline = series === "ln"
      ? (difficulty.lnTimeline || difficulty.lnDifficultyTimeline)
      : (difficulty.riceTimeline || difficulty.timeline);
    if (!timeline || typeof timeline !== "object") return [];

    const points = [];
    if (Array.isArray(timeline.points)) {
      timeline.points.forEach(function (point) {
        const timeMs = Number(point && (point.timeMs ?? point.time));
        const value = Number(point && point.value);
        if (Number.isFinite(timeMs) && Number.isFinite(value) && timeMs >= 0) {
          points.push({ timeMs: timeMs, value: value });
        }
      });
    } else if (Array.isArray(timeline.times) && Array.isArray(timeline.values)) {
      const count = Math.min(timeline.times.length, timeline.values.length);
      for (let index = 0; index < count; index++) {
        const timeMs = Number(timeline.times[index]);
        const value = Number(timeline.values[index]);
        if (Number.isFinite(timeMs) && Number.isFinite(value) && timeMs >= 0) {
          points.push({ timeMs: timeMs, value: value });
        }
      }
    }

    points.sort(function (left, right) { return left.timeMs - right.timeMs; });
    const ordered = [];
    points.forEach(function (point) {
      if (!ordered.length || point.timeMs > ordered[ordered.length - 1].timeMs) {
        ordered.push(point);
      }
    });
    return ordered.length >= 2 ? ordered : [];
  }

  function timelineSeriesSignature(points) {
    if (!points.length) return "";
    let checksum = 0;
    const stride = Math.max(1, Math.floor(points.length / 32));
    points.forEach(function (point, index) {
      if (index % stride === 0 || index === points.length - 1) {
        checksum += (point.timeMs * 0.000001 + point.value) * (index + 1);
      }
    });
    const first = points[0];
    const last = points[points.length - 1];
    return [points.length, first.timeMs, first.value, last.timeMs, last.value, checksum].join(":");
  }

  function timelineCursorMs(snapshot) {
    const coachTime = Number(snapshot && snapshot.pauseCoach && snapshot.pauseCoach.mapProgressMs);
    if (Number.isFinite(coachTime) && coachTime >= 0) return coachTime;
    const replayTime = Number(snapshot && snapshot.replay && snapshot.replay.mapProgressMs);
    return Number.isFinite(replayTime) && replayTime >= 0 ? replayTime : null;
  }

  function interpolateTimelineValue(points, timeMs) {
    if (!points.length || !Number.isFinite(timeMs)) return null;
    if (timeMs <= points[0].timeMs) return points[0].value;
    const last = points[points.length - 1];
    if (timeMs >= last.timeMs) return last.value;
    for (let index = 1; index < points.length; index++) {
      const right = points[index];
      if (timeMs <= right.timeMs) {
        const left = points[index - 1];
        const span = right.timeMs - left.timeMs;
        const ratio = span > 0 ? (timeMs - left.timeMs) / span : 0;
        return left.value + (right.value - left.value) * ratio;
      }
    }
    return last.value;
  }

  function formatTimelineTime(timeMs) {
    const seconds = Math.max(0, Math.round(Number(timeMs) / 1000));
    const minutes = Math.floor(seconds / 60);
    return `${minutes}:${String(seconds % 60).padStart(2, "0")}`;
  }

  function replayMapDurationMs(snapshot, replay) {
    const directCandidates = [
      replay && replay.mapDurationMs,
      replay && replay.totalDurationMs,
      replay && replay.durationMs,
    ].map(Number).filter(function (value) {
      return Number.isFinite(value) && value > 0;
    });

    const timelineCandidates = [
      readDifficultyTimeline(snapshot, "rice"),
      readDifficultyTimeline(snapshot, "ln"),
    ].filter(function (points) {
      return points.length > 0;
    }).map(function (points) {
      return points[points.length - 1].timeMs;
    });

    const candidates = directCandidates.concat(timelineCandidates);
    return candidates.length ? Math.max.apply(Math, candidates) : null;
  }

  function formatReplayMapTime(snapshot, replay) {
    const elapsedMs = Number(replay && replay.mapProgressMs);
    const durationMs = replayMapDurationMs(snapshot, replay);
    if (!Number.isFinite(elapsedMs) && durationMs == null) return "—";
    const elapsed = Number.isFinite(elapsedMs) && elapsedMs >= 0
      ? formatTimelineTime(elapsedMs)
      : "—";
    const duration = durationMs == null ? "—" : formatTimelineTime(durationMs);
    return `${elapsed} / ${duration}`;
  }

  function renderDifficultyTimeline(snapshot) {
    const container = byId("overlay-difficulty-timeline");
    if (!container) return;

    const ricePoints = readDifficultyTimeline(snapshot, "rice");
    const lnPoints = readDifficultyTimeline(snapshot, "ln");
    const series = [];
    if (ricePoints.length >= 2) series.push({ key: "rice", points: ricePoints });
    if (lnPoints.length >= 2) series.push({ key: "ln", points: lnPoints });
    const area = byId("overlay-difficulty-timeline-area");
    const line = byId("overlay-difficulty-timeline-line");
    const lnArea = byId("overlay-difficulty-timeline-ln-area");
    const lnLine = byId("overlay-difficulty-timeline-ln-line");
    const setPathVisibility = function (element, path, visible) {
      if (!element) return;
      // SVGPathElement does not consistently reflect the HTMLElement.hidden
      // property. The LN paths start with a literal `hidden` attribute in the
      // preset markup, so clear/set the attribute explicitly or the browser
      // keeps them display:none even after a valid LN graph arrives.
      if (typeof element.setAttribute === "function") {
        element.setAttribute("d", visible ? path : "");
        if (visible) {
          if (typeof element.removeAttribute === "function") element.removeAttribute("hidden");
        } else {
          element.setAttribute("hidden", "");
        }
      }
      element.hidden = !visible;
    };
    if (!series.length) {
      container.hidden = true;
      container.__overlayTimelineSeriesSignature = null;
      setPathVisibility(area, "", false);
      setPathVisibility(line, "", false);
      setPathVisibility(lnArea, "", false);
      setPathVisibility(lnLine, "", false);
      text("overlay-difficulty-timeline-rice-legend", "", "");
      text("overlay-difficulty-timeline-ln-legend", "", "");
      return;
    }

    container.hidden = false;
    let startTime = Number.POSITIVE_INFINITY;
    let endTime = 0;
    let minValue = Number.POSITIVE_INFINITY;
    let maxValue = Number.NEGATIVE_INFINITY;
    series.forEach(function (entry) {
      startTime = Math.min(startTime, entry.points[0].timeMs);
      endTime = Math.max(endTime, entry.points[entry.points.length - 1].timeMs);
      entry.points.forEach(function (point) {
        minValue = Math.min(minValue, point.value);
        maxValue = Math.max(maxValue, point.value);
      });
    });
    const valueSpan = Math.max(0.000001, maxValue - minValue);
    const timeSpan = Math.max(1, endTime - startTime);
    const width = 1000;
    const height = 180;
    const paddingTop = 8;
    const paddingBottom = 8;
    const plotHeight = height - paddingTop - paddingBottom;
    const x = function (timeMs) { return ((timeMs - startTime) / timeSpan) * width; };
    const y = function (value) { return paddingTop + (1 - (value - minValue) / valueSpan) * plotHeight; };
    const pathFor = function (points) {
      return points.map(function (point, index) {
        return (index === 0 ? "M" : "L")
          + " " + x(point.timeMs).toFixed(2)
          + " " + y(point.value).toFixed(2);
      }).join(" ");
    };
    const riceLinePath = pathFor(ricePoints);
    const lnLinePath = pathFor(lnPoints);
    const riceAreaPath = riceLinePath
      ? riceLinePath + " L " + width.toFixed(2) + " " + height.toFixed(2)
        + " L 0 " + height.toFixed(2) + " Z"
      : "";
    const lnAreaPath = lnLinePath
      ? lnLinePath + " L " + width.toFixed(2) + " " + height.toFixed(2)
        + " L 0 " + height.toFixed(2) + " Z"
      : "";
    const seriesSignature = timelineSeriesSignature(ricePoints)
      + "|" + timelineSeriesSignature(lnPoints);
    if (container.__overlayTimelineSeriesSignature !== seriesSignature) {
      container.__overlayTimelineSeriesSignature = seriesSignature;
      setPathVisibility(area, riceAreaPath, ricePoints.length >= 2);
      setPathVisibility(line, riceLinePath, ricePoints.length >= 2);
      setPathVisibility(lnArea, lnAreaPath, lnPoints.length >= 2);
      setPathVisibility(lnLine, lnLinePath, lnPoints.length >= 2);
      text("overlay-difficulty-timeline-start", formatTimelineTime(startTime), "0:00");
      text("overlay-difficulty-timeline-end", formatTimelineTime(endTime), "—");
      text("overlay-difficulty-timeline-rice-legend", ricePoints.length >= 2 ? "Rice" : "", "");
      text("overlay-difficulty-timeline-ln-legend", lnPoints.length >= 2 ? "LN" : "", "");
    }

    const cursor = byId("overlay-difficulty-timeline-cursor");
    const cursorTime = timelineCursorMs(snapshot);
    if (cursor && typeof cursor.setAttribute === "function" && Number.isFinite(cursorTime)) {
      const boundedTime = Math.max(startTime, Math.min(endTime, cursorTime));
      const cursorX = x(boundedTime).toFixed(2);
      cursor.setAttribute("x1", cursorX);
      cursor.setAttribute("x2", cursorX);
      cursor.setAttribute("y1", "0");
      cursor.setAttribute("y2", String(height));
      cursor.hidden = false;
      const riceValue = interpolateTimelineValue(ricePoints, boundedTime);
      const lnValue = interpolateTimelineValue(lnPoints, boundedTime);
      let current = formatTimelineTime(boundedTime);
      if (riceValue !== null && lnValue !== null) {
        current += " · Rice " + formatNumber(riceValue, 2) + " · LN " + formatNumber(lnValue, 2);
      } else if (riceValue !== null) {
        // Preserve the compact legacy label when only the aggregate/Rice
        // series is available.
        current += " · " + formatNumber(riceValue, 2);
      } else if (lnValue !== null) {
        current += " · LN " + formatNumber(lnValue, 2);
      }
      text("overlay-difficulty-timeline-current", current, "—");
    } else {
      if (cursor) cursor.hidden = true;
      text("overlay-difficulty-timeline-current", "—", "—");
    }
  }

  function renderReplay(snapshot) {
    const replay = snapshot.replay;
    const hasReplayNodes = byId("overlay-replay") || byId("overlay-replay-ur") || byId("overlay-replay-insights");
    const isReplayPreset = document.documentElement.classList.contains("overlay-layout-companella-replay");
    if (!replay && !hasReplayNodes && !isReplayPreset) {
      const container = byId("overlay-replay");
      if (container) container.hidden = true;
      return;
    }
    const container = byId("overlay-replay");
    if (container) container.hidden = false;
    // For companella-replay without data, fabricate empty replay so block stays visible as demo
    const effectiveReplay = replay || (isReplayPreset ? { hasData: false, ur: null, meanMs: null, medianMs: null, sampleCount: null, earlyCount: null, lateCount: null, fidelity: "", reason: "", columns: [], insights: [{ code: "demo", message: "No .osr yet — play a map to see UR/bias per column" }], hasData: false } : null);
    if (!effectiveReplay) return;
    const r = effectiveReplay;

    function fmt(value, digits) {
      return formatNumber(value, digits) || "—";
    }

    text("overlay-replay-ur", r.ur == null ? "—" : fmt(r.ur, 1), "—");
    text("overlay-replay-score", r.score == null ? "—" : String(r.score), "—");
    text("overlay-replay-map-time", formatReplayMapTime(snapshot, r), "—");
    text("overlay-replay-accuracy", r.accuracy == null ? "—" : formatAccuracyPercentage(r.accuracy), "—");
    text("overlay-replay-mean", r.meanMs == null ? "—" : fmt(r.meanMs, 1) + " ms", "—");
    text("overlay-replay-median", r.medianMs == null ? "—" : fmt(r.medianMs, 1) + " ms", "—");
    text("overlay-replay-sample", r.sampleCount == null ? "—" : String(r.sampleCount), "—");
    text("overlay-replay-fidelity", r.fidelity ? r.fidelity.replace("replay.fidelity.", "") : (r.hasData ? "exact" : ""), "");

    const early = r.earlyCount, late = r.lateCount;
    const earlyLate = early != null || late != null ? `${early ?? 0} / ${late ?? 0}` : "—";
    text("overlay-replay-earlylate", earlyLate, "—");

    const colChart = byId("overlay-replay-columns");
    if (colChart) {
      colChart.textContent = "";
      const cols = Array.isArray(r.columns) ? r.columns : [];
      colChart.hidden = cols.length === 0;
      cols.forEach(function (col) {
        const item = document.createElement("div");
        item.className = "overlay-replay-column";
        const label = document.createElement("span");
        label.className = "overlay-replay-col-label";
        label.textContent = `C${col.column + 1}`;
        const bias = document.createElement("span");
        bias.className = "overlay-replay-col-bias";
        bias.textContent = col.biasMs == null ? "—" : fmt(col.biasMs, 1);
        bias.title = col.biasMs == null ? "" : `bias ${fmt(col.biasMs,1)}ms`;
        const ur = document.createElement("span");
        ur.className = "overlay-replay-col-ur";
        ur.textContent = col.ur == null ? "—" : fmt(col.ur, 0);
        item.append(label, bias, ur);
        colChart.appendChild(item);
      });
    }

    const insightsEl = byId("overlay-replay-insights");
    if (insightsEl) {
      const insights = Array.isArray(r.insights) ? r.insights : [];
      insightsEl.textContent = "";
      insightsEl.hidden = insights.length === 0;
      insights.forEach(function (insight) {
        const line = document.createElement("div");
        line.className = "overlay-replay-insight";
        line.textContent = insight.message || String(insight.code || "");
        line.title = insight.message || "";
        insightsEl.appendChild(line);
      });
      if (insights.length === 0 && r.reason) {
        const line = document.createElement("div");
        line.className = "overlay-replay-insight overlay-replay-reason";
        line.textContent = r.reason;
        insightsEl.appendChild(line);
        insightsEl.hidden = false;
      }
    }
  }

  function renderPauseCoach(snapshot) {
    const container = byId("overlay-pause-coach");
    if (!container) return;

    const pc = snapshot && snapshot.pauseCoach;
    if (!pc) {
      container.hidden = true;
      return;
    }

    const timing = pc.timing || {};
    const performance = pc.performance || {};
    const overall = pc.overall || {};
    const recent = pc.recent || {};
    const state = String(pc.state || "").toLowerCase();
    const hasMeaningfulData = pc.hasData !== false || timing.sampleCount || (pc.insights || []).length;
    container.hidden = !hasMeaningfulData && state === "unavailable";
    container.dataset.state = state || "unknown";
    container.dataset.quality = String(pc.dataQuality || "Unavailable").toLowerCase();

    function fmt(value, digits) {
      return formatNumber(value, digits) || "—";
    }

    const stateLabels = {
      waitingforgame: "Waiting for a play",
      playing: "Analyzing current attempt",
      paused: "Paused — diagnosis ready",
      insufficientdata: "Paused — not enough telemetry",
      ready: "Attempt complete",
      unavailable: "Unavailable for this mode",
    };
    const statusLabel = stateLabels[state] || (pc.fidelity || "provisional");
    text("overlay-pause-status", statusLabel, "—");
    text("overlay-pause-coach-subtitle", pc.reason || "Deterministic, evidence-backed realtime analysis", "—");

    const fidelityRaw = pc.fidelity ? String(pc.fidelity) : (pc.isProvisional ? "provisional" : "");
    const fidelityLabel = fidelityRaw ? fidelityRaw.replace("replay.fidelity.", "") : "";
    const marginRaw = timing.timingMargin != null ? timing.timingMargin : timing.margin;
    const margin = String(marginRaw || "").trim().toLowerCase();

    const bias = timing.meanMs != null ? timing.meanMs : timing.driftMs;
    text("overlay-pause-bias", bias == null ? "—" : fmt(bias, 1) + " ms", "—");

    text("overlay-pause-ur", timing.unstableRate == null ? "—" : fmt(timing.unstableRate, 1), "—");

    // Pause Coach owns canonical accuracy (0..1). The renderer deliberately
    // does not infer whether a value is a fraction or a percentage.
    const accuracyValue = recent.accuracy ?? performance.recentAccuracy ?? overall.accuracy ?? pc.accuracy;
    text("overlay-pause-accuracy", accuracyValue != null ? fmt(Number(accuracyValue) * 100, 2) + "%" : "—", "—");
    text("overlay-pause-score", pc.score ?? overall.score, "—");
    text("overlay-pause-combo", pc.combo ?? overall.combo, "—");

    const section = pc.section || {};
    text("overlay-pause-section", section.label || section.dominantPatternKind || "—", "—");

    let recentText = "—";
    if (performance.recentHits != null || performance.recentMisses != null) {
      const rh = performance.recentHits != null ? String(performance.recentHits) : "0";
      const rm = performance.recentMisses != null ? String(performance.recentMisses) : "0";
      recentText = rh + " / " + rm;
    } else if (performance.wholeHits != null || performance.wholeMisses != null) {
      const wh = performance.wholeHits != null ? String(performance.wholeHits) : "0";
      const wm = performance.wholeMisses != null ? String(performance.wholeMisses) : "0";
      recentText = wh + " / " + wm;
    }
    text("overlay-pause-recent", recentText, "—");

    const primary = byId("overlay-pause-coach-primary");
    const secondary = byId("overlay-pause-coach-secondary");
    const legacyInsightsLayout = document.documentElement.classList.contains("overlay-layout-companella-replay");
    if (primary) {
      primary.textContent = "";
      const insights = Array.isArray(pc.insights) ? pc.insights : [];
      const first = insights[0];
      primary.hidden = legacyInsightsLayout || !first || state === "waitingforgame";
      if (first) {
        primary.dataset.severity = String(first.severity || "info").toLowerCase();
        const title = document.createElement("strong");
        title.textContent = first.title || first.message || first.code || "Observation";
        const description = document.createElement("span");
        description.textContent = first.description || first.message || "";
        const evidence = document.createElement("small");
        evidence.textContent = first.evidence || "";
        primary.append(title, description, evidence);
      }
    }

    if (secondary) {
      secondary.textContent = "";
      const secondaryInsights = (Array.isArray(pc.insights) ? pc.insights : []).slice(1, 4);
      secondary.hidden = legacyInsightsLayout || secondaryInsights.length === 0;
      secondaryInsights.forEach(function (insight) {
        const item = document.createElement("div");
        item.className = "overlay-pause-coach-item";
        item.dataset.severity = String(insight.severity || "info").toLowerCase();
        const title = document.createElement("strong");
        title.textContent = insight.title || insight.code || "Observation";
        const evidence = document.createElement("span");
        evidence.textContent = insight.evidence || insight.message || "";
        item.append(title, evidence);
        secondary.appendChild(item);
      });
    }

    const insightsEl = byId("overlay-pause-insights");
    if (insightsEl) {
      const insights = Array.isArray(pc.insights) ? pc.insights : [];
      insightsEl.textContent = "";
      // Standalone presets already place insight #1 in Primary and the rest
      // in Secondary. The generic list is intentionally retained only by the
      // legacy Companella Replay layout.
      const legacyList = legacyInsightsLayout;
      insightsEl.hidden = !legacyList || insights.length === 0;
      if (legacyList) insights.forEach(function (insight) {
          const line = document.createElement("div");
          line.className = "overlay-replay-insight";
          line.dataset.severity = String(insight.severity || "info").toLowerCase();
          line.textContent = insight.message || insight.description || String(insight.code || "");
          line.title = [insight.evidence, insight.dataQuality, insight.confidenceLabel].filter(Boolean).join(" · ");
          insightsEl.appendChild(line);
        });
    }

    const diagnostics = byId("overlay-pause-coach-diagnostics");
    if (diagnostics) {
      diagnostics.textContent = "";
      const technicalState = ["unavailable", "insufficientdata", "error"].includes(state);
      const items = technicalState && Array.isArray(pc.diagnostics) ? pc.diagnostics.filter(Boolean).slice(0, 3) : [];
      diagnostics.hidden = technicalState && items.length === 0;
      if (!technicalState) {
        diagnostics.dataset.kind = "provenance";
        diagnostics.textContent = "Data quality: " + String(pc.dataQuality || recent.accuracyProvenance || "Observed");
      }
      items.forEach(function (diagnostic) {
        const line = document.createElement("span");
        line.textContent = String(diagnostic).replace(/^pausecoach\.[^:]+:\s*/i, "");
        diagnostics.appendChild(line);
      });
    }
  }

  var lastPauseCoachRenderTrace = "";
  function tracePauseCoachRender(snapshot) {
    var coach = snapshot && snapshot.pauseCoach;
    if (!coach) return;
    var gameplay = snapshot.gameplay || {};
    var replay = snapshot.replay || {};
    var overall = coach.overall || {};
    var judgements = overall.judgements || {};
    var hitCount = [judgements.count300, judgements.count200, judgements.count100, judgements.count50,
      judgements.countGeki, judgements.countKatu, judgements.countMiss]
      .filter(function (value) { return value != null; })
      .reduce(function (sum, value) { return sum + Number(value || 0); }, 0);
    var trace = {
      source: snapshot.nativePauseCoach === true
        || snapshot.extensions && snapshot.extensions.nativePauseCoach === true
        ? "native-render"
        : "adapter-render",
      normalizedIsPlaying: gameplay.isPlaying == null ? null : gameplay.isPlaying,
      normalizedIsPaused: gameplay.isPaused == null ? null : gameplay.isPaused,
      runtimeState: gameplay.state || "",
      beatmapId: snapshot.beatmap && snapshot.beatmap.id || "",
      mapTimeMs: coach.mapProgressMs == null ? replay.mapProgressMs : coach.mapProgressMs,
      score: coach.score == null ? replay.score : coach.score,
      accuracy: coach.accuracy == null ? replay.accuracy : coach.accuracy,
      judgementCount: hitCount,
      hitErrorArrayLength: Array.isArray(replay.recentOffsets) ? replay.recentOffsets.length : 0,
      sessionId: coach.sessionId || "",
      coachState: coach.state || "",
    };
    var signature = JSON.stringify(trace);
    if (signature === lastPauseCoachRenderTrace) return;
    lastPauseCoachRenderTrace = signature;
    try {
      var encoded = encodeURIComponent(JSON.stringify(trace));
      if (typeof window.__overlayHostSend === "function") window.__overlayHostSend("overlay:pause-coach-render-debug:" + encoded);
    } catch (exception) {
      // Diagnostics must never interfere with rendering.
    }
  }

  function renderMainCard(snapshot) {
    var difficulty = snapshot.difficulty || {};
    var starText = difficulty.starLabel || formatNumber(difficulty.starRating, 2) || "—";
    var unit = difficulty.unit || "SR";
    var starValue = starText === "—" ? starText : (starText.trim().toLowerCase().endsWith(unit.toLowerCase()) ? starText : starText + " " + unit);
    text("rework-star", starValue, "—");
    var lnValue = difficulty.lnPercent == null ? Number.NaN : Number(difficulty.lnPercent);
    var lnLabel = Number.isFinite(lnValue) ? formatNumber(lnValue, 1) + "%" : "—";
    var keyCount = difficulty.keys == null ? Number.NaN : Number(difficulty.keys);
    var keys = Number.isFinite(keyCount) ? String(difficulty.keys) : "—";
    text("rework-meta", "LN%: " + lnLabel + " · Keys: " + keys, "LN — · Keys —");
    var rc = rank(snapshot, "rc-dan") || {};
    var ln = rank(snapshot, "ln-dan") || {};
    var hasLnPercent = Number.isFinite(lnValue) && lnValue > 0;
    var rcHas = rankHasValue(rc);
    var lnHas = hasLnPercent && rankHasValue(ln);
    if (rcHas || lnHas) {
      var rcText = rc.value || "—";
      var lnText = ln.value || "—";
      text("rework-diff", lnHas ? rcText + " || " + lnText : rcText, "—");
    } else {
      text("rework-diff", "—", "—");
    }
    var card = document.querySelector(".main-card");
    if (card) {
      card.classList.remove("card-hidden-by-play");
      if (card.getAttribute("aria-hidden") === "true") card.removeAttribute("aria-hidden");
    }
  }

  function renderSignature(snapshot) {
    const beatmap = snapshot.beatmap || {};
    const difficulty = snapshot.difficulty || {};
    const ranks = (Array.isArray(snapshot.ranks) ? snapshot.ranks : []).map(function (entry) {
      return [entry.systemId, entry.value, entry.numericValue, entry.isPrimary];
    });
    const skills = (Array.isArray(snapshot.skills) ? snapshot.skills : []).map(function (skill) {
      return [skill.id, skill.label, skill.value, skill.valueLabel, skill.normalizedValue, skill.detail];
    });
    const replay = snapshot.replay || {};
    const coach = snapshot.pauseCoach || {};
    const timing = coach.timing || {};
    const performance = coach.performance || {};
    const overall = coach.overall || {};
    const recent = coach.recent || {};
    const section = coach.section || {};
    const insights = (Array.isArray(coach.insights) ? coach.insights : []).slice(0, 4).map(function (insight) {
      return [insight.code, insight.title, insight.description, insight.message, insight.evidence, insight.severity];
    });
    const replayColumns = (Array.isArray(replay.columns) ? replay.columns : []).map(function (column) {
      return [column.column, column.biasMs, column.ur];
    });
    const replayInsights = (Array.isArray(replay.insights) ? replay.insights : []).map(function (insight) {
      return [insight.code, insight.message];
    });
    const gameplay = snapshot.gameplay || {};
    return JSON.stringify({
      beatmap: [beatmap.id, beatmap.setId, beatmap.artist, beatmap.title, beatmap.version,
        beatmap.mapper, beatmap.bpmLabel, backgroundUrlFor(beatmap)],
      gameplay: [gameplay.state, gameplay.isPlaying, gameplay.isPaused, gameplay.isFocused],
      difficulty: [difficulty.chartRate, difficulty.starRating, difficulty.starLabel, difficulty.unit,
        difficulty.starRatingProvider, difficulty.starRatingAlgorithm, difficulty.lnPercent, difficulty.keys,
        difficulty.msdProvider, difficulty.performanceProvider, difficulty.performanceMsd, difficulty.performanceAccuracy, difficulty.performanceRate,
        difficulty.performanceDan?.value, difficulty.performanceAccuracyTimeline,
        timelineSeriesSignature(readDifficultyTimeline(snapshot, "rice")),
        timelineSeriesSignature(readDifficultyTimeline(snapshot, "ln")),
        timelineCursorMs(snapshot)],
      ranks,
      skills,
      replay: [replay.hasData, replay.ur, replay.score, replay.mapProgressMs,
        replay.mapDurationMs, replay.totalDurationMs, replay.durationMs, replay.accuracy,
        replay.meanMs, replay.medianMs, replay.sampleCount, replay.earlyCount, replay.lateCount,
        replay.fidelity, replay.reason, replayColumns, replayInsights],
      pauseCoach: [coach.state, coach.hasData, coach.reason, coach.fidelity, coach.sessionId,
        coach.mapProgressMs, coach.score, coach.accuracy, coach.combo,
        timing.meanMs, timing.driftMs, timing.unstableRate, timing.sampleCount, timing.timingMargin,
        performance.recentHits, performance.recentMisses, performance.recentAccuracy,
        performance.wholeHits, performance.wholeMisses, overall.accuracy, overall.score, overall.combo,
        recent.accuracy, section.label, section.dominantPatternKind, insights],
    });
  }

  var lastRenderSignature = "";

  function renderNow(snapshot, force) {
    const effectiveSnapshot = snapshot;
    // The legacy analyser can mutate #status after the application snapshot
    // was accepted. Reassert this single application-owned field even when
    // the data signature is unchanged; otherwise an asynchronous source
    // error can remain visible until map time or another metric changes.
    renderBeatmapStatus(effectiveSnapshot && effectiveSnapshot.beatmap || {});
    const viewState = window.__overlayLatestViewState;
    const activeKey = beatmapKey(effectiveSnapshot);
    const nativePending = viewState?.analysisPending === true && activeKey &&
      activeKey === beatmapKey({ beatmap: viewState.beatmap || { id: viewState.beatmapId } });
    const analyzed = effectiveSnapshot?.difficulty?.starRating > 0;
    const loading = !analyzed && (effectiveSnapshot?.extensions?.analysisPending === true || Boolean(nativePending));
    document.documentElement.classList.toggle("overlay-map-loading", loading);
    document.documentElement.classList.toggle("overlay-map-ready", analyzed);
    document.querySelector("[data-overlay-host-root]")?.setAttribute("aria-busy", String(loading));
    const signature = renderSignature(effectiveSnapshot);
    if (!force && signature === lastRenderSignature) return;
    lastRenderSignature = signature;
    tracePauseCoachRender(effectiveSnapshot);
    renderSummary(effectiveSnapshot);
    renderSkills(effectiveSnapshot);
    renderDifficultyTimeline(effectiveSnapshot);
    renderReplay(effectiveSnapshot);
    renderPauseCoach(effectiveSnapshot);
    renderMainCard(effectiveSnapshot);
    renderStarRatingColor(effectiveSnapshot);
    if (typeof window.__overlayHostQueueSizeReport === "function") {
      window.__overlayHostQueueSizeReport();
    }
  }

  function scheduleSnapshot(effectiveSnapshot, force) {
    window.__overlayLatestAnalysisSnapshot = effectiveSnapshot;
    if (force) {
      renderNow(effectiveSnapshot, true);
      return;
    }

    // The application reducer and producer arbitration have already accepted
    // this snapshot. Render it immediately; a wall-clock delay here made
    // modifier changes and realtime values appear late or out of order.
    renderNow(effectiveSnapshot, false);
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

  if (window.__overlayLatestAnalysisSnapshot) render(window.__overlayLatestAnalysisSnapshot);
})();

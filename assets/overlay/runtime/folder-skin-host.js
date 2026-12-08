(function mountFolderSkin(options) {
  window.__overlayFolderSurface?.dispose();
  const root = document.documentElement;
  root.classList.remove("overlay-layout-companella", "overlay-layout-companella-radar", "overlay-layout-mania-tracker-like", "overlay-layout-custom");
  root.classList.add("launcher-overlay-host", "launcher-folder-skin");
  root.classList.toggle("launcher-transparent-overlay", options.overlayMode);
  document.getElementById("launcher-host-style")?.remove();
  document.getElementById("launcher-interaction-style")?.remove();
  document.querySelector("[data-overlay-host-root]")?.removeAttribute("data-overlay-host-root");
  const style = document.createElement("style");
  style.textContent = options.css;
  document.head.appendChild(style);
  const card = document.createElement("div");
  card.id = "folder-skin-host";
  card.setAttribute("data-overlay-host-root", "");
  const frame = document.createElement("iframe");
  frame.title = options.name;
  frame.setAttribute("sandbox", "allow-scripts allow-same-origin");
  frame.referrerPolicy = "no-referrer";
  const origin = new URL(options.url).origin;
  let width = options.width;
  let height = options.height;
  card.style.width = width + "px";
  card.style.height = height + "px";
  let latest;
  let canSend = false;
  let booted = false;
  let loaded = false;
  let failed = false;
  let pendingError;
  const timeout = window.setTimeout(() => fail(options.language === "ru"
    ? "Скин не завершил загрузку. Проверьте index.html и подключённые скрипты."
    : "Skin did not finish loading. Check index.html and its scripts."), 10000);

  let statusSent;
  function flushStatus() {
    const status = card.dataset.skinReady;
    if (status == null || !window.__overlayHostSend) return;
    if (statusSent !== status && window.__overlayHostSend(
      (status === "true" ? "overlay:skin-ready:" : "overlay:skin-failed:") + options.mountId)) statusSent = status;
    if (!pendingError) return;
    window.dispatchEvent(new CustomEvent("overlay:runtime-error", {
      detail: { operation: options.name, message: pendingError }
    }));
    pendingError = null;
  }

  function fail(message) {
    if (failed) return;
    failed = true;
    window.clearTimeout(timeout);
    card.dataset.skinReady = "false";
    pendingError = message;
    flushStatus();
  }

  function markReady() {
    if (failed) return;
    window.clearTimeout(timeout);
    card.dataset.skinReady = "true";
    flushStatus();
  }
  let raf = 0;

  function fitPreview() {
    if (options.overlayMode) return;
    const scale = Math.min(options.scale, Math.max(1, window.innerWidth - 24) / width,
      Math.max(1, window.innerHeight - 24) / height);
    card.style.setProperty("--folder-preview-scale", String(scale));
  }

  function send() {
    raf = 0;
    if (canSend && latest) frame.contentWindow?.postMessage({ type: "mania:state", state: latest }, origin);
  }

  function onLoad() {
    frame.removeAttribute("data-skin-input");
    sendInputMode();
    loaded = true;
    canSend = true;
    send();
    if (booted && !options.requireFirstRender) markReady();
  }

  function sendInputMode() {
    frame.contentWindow?.postMessage({ type: "mania:input-mode", overlayMode: options.overlayMode }, origin);
  }

  function onMessage(event) {
    if (event.source !== frame.contentWindow || event.origin !== origin) return;
    const type = event.data?.type;
    if (type === "mania:error" && typeof event.data.message === "string") {
      fail(event.data.message.slice(0, 2048));
      return;
    }
    if (type === "mania:boot") {
      booted = true;
      if (loaded && !options.requireFirstRender) markReady();
      return;
    }
    if (type === "mania:rendered") {
      markReady();
      return;
    }
    if (type === "mania:ready") {
      canSend = true;
      send();
      return;
    }
    if (type === "mania:input-request") {
      sendInputMode();
      return;
    }
    if (type === "mania:input-ready" && options.overlayMode) {
      frame.setAttribute("data-skin-input", "");
      return;
    }
    if (type === "mania:drag" || type === "mania:wheel") {
      if (!options.overlayMode || !frame.hasAttribute("data-skin-input")) return;
      if (type === "mania:drag") window.__overlayHostSend?.("overlay:native-drag");
      else if (event.data.direction === 1 || event.data.direction === -1) {
        window.__overlayHostRuntime?.scaleByWheel(event.data.direction);
      }
      return;
    }
    if (type !== "mania:size") return;
    const size = event.data;
    if (![size.width, size.height].every(n => Number.isFinite(n) && n >= 1 && n <= 16384)) return;
    width = Math.ceil(size.width);
    height = Math.ceil(size.height);
    card.style.width = width + "px";
    card.style.height = height + "px";
    card.dataset.skinSized = "true";
    fitPreview();
    window.__overlayHostQueueSizeReport?.();
  }

  window.__overlayFolderSurface = {
    flushStatus,
    publish(snapshot, force, view) {
      const beatmap = { ...snapshot.beatmap };
      const background = window.__overlaySnapshotStream?.backgroundUrlFor(beatmap);
      if (background) {
        try { beatmap.backgroundUrl = new URL(background, document.baseURI).href; }
        catch { beatmap.backgroundUrl = ""; }
      }
      const id = snapshot.beatmap?.id;
      const source = options.useManiaTracker ? "mania-tracker" : String(id || "").startsWith("etterna-") ? "etterna" : "tosu";
      const config = window.__overlayHostConfig || {};
      latest = { ...view, ...snapshot, beatmap, schemaVersion: 1, source, language: options.language,
        modeTags: source === "tosu" ? window.__overlayAnalyzerAdapter?.modeTagsFor?.(id) ?? [] : [],
        labels: { overallMsdLabel: config.overallMsdLabel, resultLabels: config.resultLabels },
        overlayMode: options.overlayMode, analysisPending: snapshot.extensions?.analysisPending ?? view?.analysisPending ?? false };
      card.setAttribute("aria-busy", String(latest.analysisPending));
      if (canSend && !raf) raf = requestAnimationFrame(send);
    },
    dispose() {
      window.clearTimeout(timeout);
      cancelAnimationFrame(raf);
      window.removeEventListener("message", onMessage);
      window.removeEventListener("resize", fitPreview);
      frame.removeEventListener("load", onLoad);
      card.remove();
      style.remove();
      root.classList.remove("launcher-folder-skin");
      delete window.__overlayFolderSurface;
    }
  };
  window.addEventListener("message", onMessage);
  window.addEventListener("resize", fitPreview);
  frame.addEventListener("load", onLoad);
  frame.src = options.url;
  card.appendChild(frame);
  document.body.appendChild(card);
  fitPreview();
  window.__overlayFolderSurface.publish({beatmap: {}, difficulty: {}, gameplay: {}, ranks: [], skills: []}, null);
})

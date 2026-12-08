(function () {
  "use strict";

  if (window.__overlayHostRuntime && typeof window.__overlayHostRuntime.dispose === "function") {
    window.__overlayHostRuntime.dispose();
  }

  const config = window.__overlayHostConfig || window._overlayHostConfig || {};
  const overlayMode = config.overlayMode === true;
  const card = document.querySelector(config.hostSelector || "body");
  const disposers = [];
  let resizeObserver = null;
  let mutationObserver = null;
  let reportFrame = null;
  let resizeGesture = null;
  let sequence = 0;
  let lastGeometry = "";
  let lastEffectiveScale = 1;
  let lastWheelAt = -Infinity;
  let requestedPercent = config.scalePercent || 100;
  let limit = config.viewportLimit;
  const clampPercent = value => Math.max(50, Math.min(180, Math.round(value)));

  function send(message) {
    try {
      if (window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === "function") {
        window.chrome.webview.postMessage(message);
        return true;
      } else if (typeof invokeCSharpAction === "function") {
        invokeCSharpAction(message);
        return true;
      }
    } catch (exception) {
      console.error("Overlay native bridge message failed", exception);
    }
    return false;
  }

  window.__overlayHostSend = send;

  function listen(target, eventName, listener, options) {
    target.addEventListener(eventName, listener, options);
    disposers.push(function () { target.removeEventListener(eventName, listener, options); });
  }

  function reportRuntimeError(operation, message) {
    try { send("overlay:error:" + encodeURIComponent(operation + " — " + message)); }
    catch (exception) { console.error("Reporting overlay runtime error failed", exception); }
  }

  listen(window, "overlay:runtime-error", function (event) {
    const detail = event && event.detail || {};
    reportRuntimeError(String(detail.operation || "Overlay runtime"), String(detail.message || "Unknown runtime error"));
  });

  listen(window, "error", function (event) {
    if (typeof event.message === "string" && event.message) {
      reportRuntimeError("JavaScript", event.error?.stack || event.message);
    }
  });

  listen(window, "unhandledrejection", function (event) {
    if (event.reason?.name !== "AbortError") {
      reportRuntimeError("JavaScript", String(event.reason?.stack || event.reason || "Unhandled promise rejection"));
    }
  });

  function enableOverlayGestures() {
    const handles = [];
    for (const direction of ["n", "s", "w", "e", "nw", "se", "ne", "sw"]) {
      const handle = document.createElement("div");
      handle.className = "overlay-resize-handle";
      handle.dataset.direction = direction;
      handle.setAttribute("aria-hidden", "true");
      document.body.appendChild(handle);
      handles.push(handle);
    }
    disposers.push(function () { handles.forEach(handle => handle.remove()); });

    const pointerEvents = typeof window.PointerEvent === "function";
    listen(window, pointerEvents ? "pointerdown" : "mousedown", function (event) {
      if (event.button !== 0 || resizeGesture) return;
      if (handles.includes(event.target)) {
        const bounds = card.getBoundingClientRect();
        if (bounds.width <= 0 || bounds.height <= 0) return;
        const direction = event.target.dataset.direction;
        resizeGesture = {
          direction, screenX: event.screenX, screenY: event.screenY, pointerId: event.pointerId,
          requestedPercent, effectivePercent: lastEffectiveScale * 100,
          x: direction.includes("w") ? -bounds.width : direction.includes("e") ? bounds.width : 0,
          y: direction.includes("n") ? -bounds.height : direction.includes("s") ? bounds.height : 0,
        };
        if (pointerEvents) event.target.setPointerCapture(event.pointerId);
      } else if (card.contains(event.target)) {
        send("overlay:native-drag");
      } else {
        return;
      }
      event.preventDefault();
      event.stopImmediatePropagation();
    }, { capture: true, passive: false });

    function updateResize(event) {
      const gesture = resizeGesture;
      if (!gesture || event.pointerId !== gesture.pointerId) return;
      const { x, y, screenX, screenY, effectivePercent } = gesture;
      const movement = ((event.screenX - screenX) * x + (event.screenY - screenY) * y) / (x * x + y * y);
      if (!Number.isFinite(movement)) return;
      requestedPercent = movement === 0 ? gesture.requestedPercent : clampPercent(effectivePercent * (1 + movement));
      queueSizeReport();
    }

    function finishResize() {
      if (!resizeGesture) return;
      const { direction, requestedPercent: startPercent } = resizeGesture;
      resizeGesture = null;
      reportSize(direction, requestedPercent !== startPercent);
    }

    listen(window, pointerEvents ? "pointermove" : "mousemove", function (event) {
      if (resizeGesture && event.pointerId === resizeGesture.pointerId && event.buttons === 0) {
        finishResize();
        return;
      }
      updateResize(event);
    }, { capture: true });
    listen(window, pointerEvents ? "pointerup" : "mouseup", function (event) {
      if (!resizeGesture || event.pointerId !== resizeGesture.pointerId || event.button !== 0) return;
      updateResize(event);
      finishResize();
      event.preventDefault();
    }, { capture: true, passive: false });

    listen(window, "blur", finishResize);
    if (pointerEvents) {
      const endCapture = function (event) {
        if (event.pointerId === resizeGesture?.pointerId) finishResize();
      };
      listen(window, "pointercancel", endCapture);
      listen(window, "lostpointercapture", endCapture, true);
    }

    listen(document, "wheel", function (event) {
      if (!event.ctrlKey || resizeGesture || event.deltaY === 0) return;
      event.preventDefault();
      scaleByWheel(event.deltaY);
    }, { capture: true, passive: false });
  }

  function scaleByWheel(deltaY) {
    const now = Date.now();
    if (!overlayMode || resizeGesture || now - lastWheelAt < 70) return;
    lastWheelAt = now;
    const effectivePercent = Math.round(lastEffectiveScale * 100);
    const next = clampPercent(deltaY < 0 ? requestedPercent + 5 : Math.min(requestedPercent, effectivePercent) - 5);
    if (next === requestedPercent) return;
    requestedPercent = next;
    reportSize("", true);
  }

  function reportSize(direction = "", commit = false) {
    if (reportFrame !== null) cancelAnimationFrame(reportFrame);
    reportFrame = null;

    // offsetWidth/Height are independent of the transform and viewport.
    // Apply the same transform that we measure, then report viewport CSS px.
    const width = card.offsetWidth;
    const height = card.offsetHeight;
    if (width <= 0 || height <= 0) return;
    const scale = requestedPercent / 100;
    lastEffectiveScale = limit ? Math.min(scale, limit.width / (width + 1), limit.height / (height + 1)) : scale;
    const scaleValue = String(lastEffectiveScale);
    if (scaleValue !== card.style.getPropertyValue("--overlay-render-scale")) {
      card.style.setProperty("--overlay-render-scale", scaleValue);
    }
    const bounds = card.getBoundingClientRect();
    const renderedWidth = Math.ceil(bounds.width);
    const renderedHeight = Math.ceil(bounds.height);
    const geometry = [requestedPercent, renderedWidth, renderedHeight].join(":");
    if (geometry === lastGeometry && !commit) return;
    const message = [
      "overlay", "geometry", config.layoutId, ++sequence, geometry, direction, commit ? "1" : "0",
    ].join(":");
    if (send(message)) lastGeometry = geometry;
  }

  function queueSizeReport() {
    if (!overlayMode || !card || reportFrame !== null) return;
    reportFrame = requestAnimationFrame(() => reportSize(resizeGesture?.direction));
  }

  window.__overlayHostQueueSizeReport = queueSizeReport;

  if (card) {
    card.setAttribute("unselectable", "on");
    card.ondragstart = function () { return false; };
    card.onselectstart = function () { return false; };

    if (overlayMode) {
      enableOverlayGestures();
    }

    listen(window, "overlay:gameplay-state", function (event) {
      const state = event && event.detail || {};
      if (typeof state.isPlaying === "boolean") send(`overlay:play:${state.isPlaying ? "1" : "0"}`);
      if (typeof state.isFocused === "boolean") {
        document.documentElement.classList.toggle("overlay-osu-focused", state.isFocused);
        send(`overlay:focus:${state.isFocused ? "1" : "0"}`);
      }
    });

    if (overlayMode) {
      if (window.ResizeObserver) {
        resizeObserver = new ResizeObserver(queueSizeReport);
        resizeObserver.observe(card, { box: "border-box" });
      } else if (window.MutationObserver) {
        mutationObserver = new MutationObserver(queueSizeReport);
        mutationObserver.observe(card, { attributes: true, childList: true, characterData: true, subtree: true });
      }
      listen(window, "resize", queueSizeReport);
      queueSizeReport();
    }
  }

  let probeFrame = null;
  let probeId = null;
  function replyToProbe() {
    if (probeFrame !== null) cancelAnimationFrame(probeFrame);
    probeFrame = null;
    if (probeId !== null) send("overlay:frame:" + probeId);
    probeId = null;
  }
  listen(document, "visibilitychange", function () {
    if (document.hidden) replyToProbe();
  });

  window.__overlayHostRuntime = {
    scaleByWheel,
    probeFrame: function (id) {
      if (probeFrame !== null) cancelAnimationFrame(probeFrame);
      probeId = id;
      if (document.hidden) replyToProbe();
      else probeFrame = requestAnimationFrame(replyToProbe);
    },
    setViewportLimit: function (layoutId, width, height) {
      if (layoutId !== config.layoutId) return;
      limit = { width, height };
      queueSizeReport();
    },
    dispose: function () {
      if (probeFrame !== null) cancelAnimationFrame(probeFrame);
      probeFrame = null;
      probeId = null;
      disposers.splice(0).forEach(function (dispose) {
        try { dispose(); }
        catch (exception) { console.error("Disposing overlay event listener failed", exception); }
      });
      if (resizeObserver) resizeObserver.disconnect();
      if (mutationObserver) mutationObserver.disconnect();
      if (reportFrame !== null) cancelAnimationFrame(reportFrame);
      if (window.__overlayHostSend === send) delete window.__overlayHostSend;
      if (window.__overlayHostQueueSizeReport === queueSizeReport) delete window.__overlayHostQueueSizeReport;
    },
  };
})();

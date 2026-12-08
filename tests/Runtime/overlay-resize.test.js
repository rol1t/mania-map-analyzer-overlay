"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const source = fs.readFileSync(path.join(__dirname, "../../assets/overlay/runtime/host.js"), "utf8");

function startHost(overlayMode, { scalePercent = 100, viewportLimit, devicePixelRatio = 1 } = {}) {
  const messages = [];
  const handles = new Map();
  const frames = new Map();
  const properties = new Map();
  let frameId = 0;
  let observeResize;
  const card = {
    offsetWidth: 1080,
    offsetHeight: 720,
    style: {
      getPropertyValue: name => properties.get(name) || "",
      setProperty: (name, value) => properties.set(name, value),
    },
    getBoundingClientRect() {
      const scale = Number(properties.get("--overlay-render-scale") || scalePercent / 100);
      return { width: this.offsetWidth * scale, height: this.offsetHeight * scale };
    },
    setAttribute() {},
    contains: element => element === card,
  };
  const window = new EventTarget();
  function ResizeObserver(callback) { observeResize = callback; }
  ResizeObserver.prototype.observe = function () {};
  ResizeObserver.prototype.disconnect = function () {};
  Object.assign(window, {
    __overlayHostConfig: { overlayMode, layoutId: 8, scalePercent, viewportLimit },
    chrome: { webview: { postMessage: message => messages.push(message) } },
    devicePixelRatio,
    PointerEvent: function () {},
    ResizeObserver,
  });
  const document = new EventTarget();
  Object.assign(document, {
    querySelector: () => card,
    body: { appendChild: handle => handles.set(handle.dataset.direction, handle) },
    createElement: () => ({
      dataset: {},
      setAttribute() {},
      setPointerCapture(id) { this.captured = id; },
      remove() { handles.delete(this.dataset.direction); },
    }),
  });
  vm.runInNewContext(source, {
    window, document, console, ResizeObserver,
    requestAnimationFrame(callback) { frames.set(++frameId, callback); return frameId; },
    cancelAnimationFrame(id) { frames.delete(id); },
  });

  function flushFrame() {
    for (const [id, callback] of [...frames]) {
      if (frames.delete(id)) callback();
    }
  }

  function dispatch(type, target, x, y = 0, pointerId = 1) {
    const event = new Event(type, { cancelable: true });
    Object.defineProperty(event, "target", { value: target });
    Object.assign(event, { button: 0, buttons: 1, pointerId, screenX: x, screenY: y });
    window.dispatchEvent(event);
  }

  function readGeometry() {
    return messages.filter(message => message.startsWith("overlay:geometry:")).map(message => {
      const [, , id, seq, scale, width, height, direction, commit] = message.split(":");
      return { id: +id, seq: +seq, scale: +scale, width: +width, height: +height, direction, commit: commit === "1" };
    });
  }

  return { window, document, card, handles, messages, dispatch, flushFrame, readGeometry,
    notifyResize: () => observeResize() };
}

test("a quiet overlay replies on the next frame and an occluded document replies without drawing", () => {
  const host = startHost(true);
  const probe = id => host.window.__overlayHostRuntime.probeFrame(id);
  const replies = () => host.messages.filter(message => message.startsWith("overlay:frame:"));
  probe(1);
  assert.deepEqual(replies(), []);
  host.flushFrame();
  assert.deepEqual(replies(), ["overlay:frame:1"]);
  probe(2);
  host.document.hidden = true;
  host.document.dispatchEvent(new Event("visibilitychange"));
  probe(3);
  host.flushFrame();
  assert.deepEqual(replies(), ["overlay:frame:1", "overlay:frame:2", "overlay:frame:3"]);
  host.document.hidden = false;
  probe(4);
  host.window.__overlayHostRuntime.dispose();
  host.flushFrame();
  assert.equal(replies().length, 3);
});

test("runtime errors and unhandled failures are forwarded for recovery and copying", () => {
  const host = startHost(false);
  function dispatch(type, details) {
    host.window.dispatchEvent(Object.assign(new Event(type), details));
  }
  dispatch("overlay:runtime-error", { detail: { operation: "Renderer", message: "Unexpected schema" } });
  dispatch("error", { message: "Broken widget", error: new Error("Broken widget") });
  dispatch("unhandledrejection", { reason: new Error("Failed async render") });
  dispatch("unhandledrejection", { reason: { name: "AbortError" } });
  dispatch("error", {}); // A failed asset load is not an exception in the widget.
  const errors = host.messages.filter(message => message.startsWith("overlay:error:"))
    .map(message => decodeURIComponent(message.slice("overlay:error:".length)));
  assert.equal(errors.length, 3);
  assert.equal(errors[0], "Renderer — Unexpected schema");
  assert.match(errors[1], /Broken widget/);
  assert.match(errors[2], /Failed async render/);
});

test("the native window receives scaled CSS pixels at fractional DPI on every gesture frame", () => {
  const host = startHost(true, { devicePixelRatio: 1.5 });
  host.flushFrame();
  assert.equal(host.handles.size, 8);
  assert.deepEqual(host.readGeometry().at(-1),
    { id: 8, seq: 1, scale: 100, width: 1080, height: 720, direction: "", commit: false });

  const west = host.handles.get("w");
  host.dispatch("pointerdown", west, 500);
  assert.equal(west.captured, 1);
  host.dispatch("pointermove", west, 392);
  host.flushFrame();
  assert.deepEqual(host.readGeometry().at(-1),
    { id: 8, seq: 2, scale: 110, width: 1188, height: 793, direction: "w", commit: false });

  host.dispatch("pointerup", west, 400, 0, 2);
  assert.equal(host.readGeometry().length, 2);
  host.dispatch("pointerup", west, 392);
  assert.equal(host.readGeometry().at(-1).commit, true);
  host.flushFrame();
  assert.equal(host.readGeometry().length, 3);

  host.dispatch("pointerdown", host.card, 500);
  assert.equal(host.messages.at(-1), "overlay:native-drag");
  host.window.__overlayHostRuntime.dispose();
  assert.equal(host.handles.size, 0);
});

test("dynamic height and the monitor limit produce complete geometry without a change in requested scale", () => {
  const host = startHost(true, { scalePercent: 155, viewportLimit: { width: 800, height: 700 } });
  host.flushFrame();
  assert.deepEqual(host.readGeometry().at(-1),
    { id: 8, seq: 1, scale: 155, width: 800, height: 533, direction: "", commit: false });
  host.card.offsetHeight = 1000;
  host.notifyResize();
  host.flushFrame();
  assert.equal(host.readGeometry().at(-1).height, 700);
  assert.ok(host.readGeometry().at(-1).width < 800);

  host.window.__overlayHostRuntime.setViewportLimit(7, 2000, 2000);
  host.flushFrame();
  assert.equal(host.readGeometry().length, 2);
  host.window.__overlayHostRuntime.setViewportLimit(8, 2000, 2000);
  host.flushFrame();
  assert.deepEqual(host.readGeometry().at(-1),
    { id: 8, seq: 3, scale: 155, width: 1674, height: 1550, direction: "", commit: false });
});

test("pointer cancellation commits the last painted size and wheel uses the same resize path", () => {
  const host = startHost(true);
  host.flushFrame();
  const corner = host.handles.get("se");
  host.dispatch("pointerdown", corner, 100, 100);
  host.dispatch("pointermove", corner, 370, 280);
  host.flushFrame();
  assert.equal(host.readGeometry().at(-1).scale, 125);
  host.dispatch("pointercancel", corner, 410, 300);
  assert.equal(host.readGeometry().at(-1).scale, 125);
  assert.equal(host.readGeometry().at(-1).commit, true);

  const wheel = new Event("wheel", { cancelable: true });
  Object.assign(wheel, { ctrlKey: true, deltaY: 120 });
  host.document.dispatchEvent(wheel);
  assert.equal(host.readGeometry().at(-1).scale, 120);
  assert.equal(host.readGeometry().at(-1).commit, true);
});

test("launcher preview leaves pointer input alone", () => {
  const host = startHost(false);
  assert.equal(host.handles.size, 0);
  host.dispatch("pointerdown", host.card, 500);
  host.flushFrame();
  assert.deepEqual(host.messages, []);
});

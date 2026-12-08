"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const input = readFileSync(path.join(__dirname, "../../assets/overlay/runtime/skin-input.js"), "utf8");

function openSkin() {
  const sent = [];
  const window = new EventTarget();
  window.PointerEvent = function () {};
  window.parent = { postMessage: message => sent.push(message) };
  vm.runInNewContext(input, { window });
  function dispatch(type, props) {
    const event = Object.assign(new Event(type, { cancelable: true }), props);
    window.dispatchEvent(event);
    return event;
  }
  return {
    sent, parent: window.parent,
    mode(overlayMode, source = window.parent) {
      dispatch("message", { source, data: { type: "mania:input-mode", overlayMode } });
    },
    down(selectors, button = 0) {
      const nodes = selectors.map(selector => ({ matches: list => list.split(",").includes(selector) }));
      return dispatch("pointerdown", { button, composedPath: () => nodes });
    },
    wheel(ctrlKey) { return dispatch("wheel", { ctrlKey, deltaY: -120 }); }
  };
}

test("preview and unrelated windows cannot activate overlay gestures", () => {
  const skin = openSkin();
  skin.mode(false);
  skin.mode(true, {});
  assert.equal(skin.down(["main"]).defaultPrevented, false);
  assert.equal(skin.wheel(true).defaultPrevented, false);
  assert.deepEqual(skin.sent.map(m => m.type), ["mania:input-request"]);
});

test("controls keep native events while background and Ctrl+wheel forward window gestures", () => {
  const skin = openSkin();
  skin.mode(true);
  for (const control of ["button", "[data-skin-interactive]", "[role=button]", "input", "a[href]", "summary"]) {
    assert.equal(skin.down(["path", "svg", control, "main"]).defaultPrevented, false);
  }
  assert.equal(skin.down(["main"], 2).defaultPrevented, false);
  assert.equal(skin.wheel(false).defaultPrevented, false);
  assert.equal(skin.down(["main"]).defaultPrevented, true);
  assert.equal(skin.wheel(true).defaultPrevented, true);
  assert.deepEqual(skin.sent.map(m => m.type), ["mania:input-request", "mania:input-ready", "mania:drag", "mania:wheel"]);
  assert.equal(skin.sent.at(-1).direction, -1);
});

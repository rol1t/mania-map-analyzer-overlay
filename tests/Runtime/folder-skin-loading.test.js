const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");
const runtime = name => fs.readFileSync(path.join(__dirname, "../../assets/overlay/runtime", name), "utf8");

function mount(requireFirstRender) {
  const window = new EventTarget();
  const sent = [], errors = [];
  let timeout, frame, card;
  window.__overlayHostSend = value => { sent.push(value); return true; };
  window.addEventListener("overlay:runtime-error", e => errors.push(e.detail));
  window.setTimeout = callback => { timeout = callback; return 1; };
  window.clearTimeout = () => { timeout = null; };
  function element(tag) {
    const el = Object.assign(new EventTarget(), {
      style: { setProperty() {} }, dataset: {}, classList: { remove() {}, add() {}, toggle() {} },
      appendChild() {}, setAttribute() {}, removeAttribute() {}, remove() {}
    });
    if (tag === "iframe") { frame = el; frame.contentWindow = { postMessage() {} }; }
    if (tag === "div") card = el;
    return el;
  }
  const document = { documentElement: element(), head: element(), body: element(),
    createElement: element, getElementById: () => null, querySelector: () => null };
  const ctx = { window, document, URL, CustomEvent, cancelAnimationFrame() {}, requestAnimationFrame() { return 1; } };
  vm.runInNewContext(runtime("folder-skin-host.js"), ctx)({
    url: "http://127.0.0.1:32040/index.html", name: "Radar", mountId: "current", width: 200,
    height: 100, overlayMode: true, requireFirstRender
  });
  return { card, sent, errors, expire: () => timeout?.(), load: () => frame.dispatchEvent(new Event("load")),
    message(type, message, origin = "http://127.0.0.1:32040") {
      window.dispatchEvent(Object.assign(new Event("message"), { source: frame.contentWindow, origin, data: { type, message } }));
    } };
}

test("a built-in skin acknowledges a rendered state and reports later errors to the launcher", () => {
  const skin = mount(true);
  skin.message("mania:boot");
  skin.load();
  skin.message("mania:ready");
  skin.message("mania:rendered", "", "http://localhost:9999");
  assert.deepEqual(skin.sent, []);
  skin.message("mania:rendered");
  skin.expire();
  assert.deepEqual(skin.sent, ["overlay:skin-ready:current"]);
  skin.message("mania:error", "Could not load dan-assets.json");
  assert.equal(skin.errors[0].operation, "Radar");
  assert.equal(skin.errors[0].message, "Could not load dan-assets.json");
  assert.equal(skin.card.dataset.skinReady, "false");
});

test("a missing skin document times out and plain HTML skins still load without the SDK", () => {
  const broken = mount(true);
  broken.load();
  broken.expire();
  assert.deepEqual(broken.sent, ["overlay:skin-failed:current"]);
  const plain = mount(false);
  plain.load();
  plain.message("mania:boot");
  assert.deepEqual(plain.sent, ["overlay:skin-ready:current"]);
});

test("the iframe forwards initialization and module errors before the skin SDK loads", () => {
  const window = new EventTarget();
  const messages = [];
  window.parent = { postMessage: message => messages.push(message) };
  vm.runInNewContext(runtime("skin-diagnostics.js"), { window });
  window.dispatchEvent(Object.assign(new Event("error"), { message: "missing renderer" }));
  window.dispatchEvent(Object.assign(new Event("unhandledrejection"), { reason: new Error("missing badges") }));
  assert.deepEqual(messages.map(item => item.type), ["mania:boot", "mania:error", "mania:error"]);
  assert.match(messages[2].message, /missing badges/);
});

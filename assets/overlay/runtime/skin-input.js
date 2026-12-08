// The iframe receives the original browser events. Only window gestures cross to the host.
let overlay = false;
const control = [
  "button", "a[href]", "input", "select", "textarea", "label", "summary",
  "[contenteditable]:not([contenteditable=false])", "[role=button]", "[data-skin-interactive]"
].join(",");

function notify(type, fields = {}) {
  window.parent.postMessage({ type, ...fields }, "*");
}

window.addEventListener("message", event => {
  if (event.source !== window.parent || event.data?.type !== "mania:input-mode") return;
  overlay = event.data.overlayMode === true;
  if (overlay) notify("mania:input-ready");
});

window.addEventListener(typeof window.PointerEvent === "function" ? "pointerdown" : "mousedown", event => {
  if (!overlay || event.defaultPrevented || event.button !== 0 || event.isPrimary === false) return;
  if (event.composedPath().some(node => node.matches?.(control))) return;
  event.preventDefault();
  notify("mania:drag");
});

window.addEventListener("wheel", event => {
  if (!overlay || event.defaultPrevented || !event.ctrlKey || !event.deltaY) return;
  event.preventDefault();
  notify("mania:wheel", { direction: Math.sign(event.deltaY) });
}, { passive: false });

notify("mania:input-request");

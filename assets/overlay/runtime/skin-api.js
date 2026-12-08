// Optional ES module for folder skins. The host sends plain structured-clone data.
import "./skin-input.js";

let latest;
const listeners = new Set();
window.addEventListener("message", event => {
  if (event.source !== window.parent || event.data?.type !== "mania:state" || event.data.state?.schemaVersion !== 1) return;
  latest = event.data.state;
  for (const listener of listeners) listener(latest);
});
window.parent.postMessage({ type: "mania:ready" }, "*");

export function subscribe(listener) {
  listeners.add(listener);
  if (latest) listener(latest);
  return () => listeners.delete(listener);
}

export function setSize(width, height) {
  window.parent.postMessage({ type: "mania:size", width, height }, "*");
}

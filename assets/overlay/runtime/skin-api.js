// Optional ES module for folder skins. The host sends plain structured-clone data.
import "./skin-input.js";

let latest;
const listeners = new Set();
let rendered = false;
function publish(listener) {
  const completion = listener(latest);
  if (!rendered) Promise.resolve(completion).then(() => {
    if (!rendered) window.parent.postMessage({ type: "mania:rendered" }, "*");
    rendered = true;
  });
}
window.addEventListener("message", event => {
  if (event.source !== window.parent || event.data?.type !== "mania:state" || event.data.state?.schemaVersion !== 1) return;
  latest = event.data.state;
  for (const listener of listeners) publish(listener);
});
window.parent.postMessage({ type: "mania:ready" }, "*");

export function subscribe(listener) {
  listeners.add(listener);
  if (latest) publish(listener);
  return () => listeners.delete(listener);
}

export function setSize(width, height) {
  window.parent.postMessage({ type: "mania:size", width, height }, "*");
}

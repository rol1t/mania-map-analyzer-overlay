// Installed before the skin's scripts, including modules that may fail to import.
(() => {
  const post = (type, message) => window.parent.postMessage({ type, message }, "*");
  window.addEventListener("error", event => {
    if (event.message || event.target?.tagName === "SCRIPT") {
      post("mania:error", String(event.error?.stack || event.message || ("Could not load " + event.target.src)).slice(0, 2048));
    }
  }, true);
  window.addEventListener("unhandledrejection", event => {
    post("mania:error", String(event.reason?.stack || event.reason || "Unhandled promise rejection").slice(0, 2048));
  });
  post("mania:boot");
})();

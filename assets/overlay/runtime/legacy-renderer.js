// Compatibility surface for the archived CSS editor and its preview.
(function () {
  const stream = window.__overlaySnapshotStream;
  const render = createCardRenderer({
    assets: window.__overlayDanAssets || {},
    backgroundUrlFor: stream.backgroundUrlFor,
    afterRender: () => window.__overlayHostQueueSizeReport?.()
  });
  stream.setRenderer((snapshot, force, view) => render({
    ...snapshot, labels: window.__overlayHostConfig, analysisPending: view?.analysisPending === true
  }, force));
})();

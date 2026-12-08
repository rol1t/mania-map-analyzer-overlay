(() => {
    const root = document.documentElement;
    const card = document.querySelector('[data-overlay-host-root]');
    const style = document.getElementById('launcher-host-style');
    if (!card || !style) return;

    const baseCss = style.textContent;
    root.style.visibility = 'hidden';

    const fitCard = () => {
        if (card.offsetWidth === 0 || card.offsetHeight === 0) return;

        const scale = Math.min(1, window.innerWidth / (card.offsetWidth + 36),
            window.innerHeight / (card.offsetHeight + 36));
        const value = Math.max(0.05, scale).toFixed(4);
        if (root.style.getPropertyValue('--overlay-host-scale') !== value) {
            root.style.setProperty('--overlay-host-scale', value);
            window._overlayPreviewFit?.();
        }
    };

    const observer = new ResizeObserver(fitCard);
    observer.observe(card, { box: 'border-box' });
    window.addEventListener('resize', fitCard);

    window.__applyCustomSkinPreview = (css) => {
        style.textContent = baseCss + '\n' + css;
        window.__overlayRenderViewState(window.__overlayLatestViewState, true);
        fitCard();
        root.style.removeProperty('visibility');
    };
})();

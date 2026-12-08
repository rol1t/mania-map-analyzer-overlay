import { setSize, subscribe } from "./skin-api.js";

const card = document.querySelector("[data-overlay-host-root]");
const tags = document.querySelector(".mode-tag-group");
let previousTags = "";
let reportedWidth, reportedHeight;
function reportSize() {
  const width = card.offsetWidth, height = card.offsetHeight;
  if (width === reportedWidth && height === reportedHeight) return;
  reportedWidth = width;
  reportedHeight = height;
  setSize(width, height);
}
new ResizeObserver(reportSize).observe(card);
// Update the outer frame even when the WebView defers resize notifications.
const visibility = new MutationObserver(changes => {
  if (changes.some(({ target, oldValue }) => target.hidden !== (oldValue !== null))) reportSize();
});
for (const section of card.querySelectorAll("[data-size-section]")) {
  visibility.observe(section, { attributes: true, attributeFilter: ["hidden"], attributeOldValue: true });
}
reportSize();

const response = await fetch("./dan-assets.json");
if (!response.ok) throw new Error("Could not load dan-assets.json");
const render = createCardRenderer({
  assets: await response.json(),
  backgroundUrlFor: beatmap => beatmap.backgroundUrl || ""
});
subscribe(state => {
  const languageChanged = document.documentElement.lang !== state.language;
  document.documentElement.lang = state.language;
  const modeTags = state.modeTags || [];
  const signature = JSON.stringify(modeTags);
  if (tags && signature !== previousTags) {
    previousTags = signature;
    tags.replaceChildren(...modeTags.map(text => {
      const tag = document.createElement("span");
      tag.className = "mode-tag";
      tag.textContent = text;
      return tag;
    }));
  }
  render(state, languageChanged);
});

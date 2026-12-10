import { setSize, subscribe } from "./skin-api.js";

import { renderPractice } from "./practice-chip.js";

const chip = document.querySelector(".practice-chip");
const svChip = document.querySelector(".sv-chip");
const skillChip = document.querySelector(".map-skill-chip");
const card = document.querySelector("[data-overlay-host-root]");
const tags = document.querySelector(".mode-tag-group");
let previousTags = "";
let reportedWidth, reportedHeight;
function reportSize() {
  const bounds = card.getBoundingClientRect();
  const width = Math.ceil(bounds.width), height = Math.ceil(bounds.height);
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
  const signature = JSON.stringify([state.language, modeTags]);
  if (tags && signature !== previousTags) {
    previousTags = signature;
    tags.replaceChildren(...modeTags.map(text => {
      const tag = document.createElement("span");
      tag.className = "mode-tag";
      tag.textContent = text;
      tag.title = state.language === "ru" ? "Режим карты: " + text : "Chart mode: " + text;
      return tag;
    }));
  }
  for (const dan of document.querySelectorAll(".overlay-comp-summary-dan-chip")) {
    dan.title = dan.textContent.trim() === "RC"
      ? (state.language === "ru" ? "Сложность коротких нот по шкале RC DAN." : "RC DAN rates difficulty on tap notes.")
      : (state.language === "ru" ? "Сложность длинных нот по шкале LN DAN." : "LN DAN rates difficulty on long notes.");
  }
  if (chip) renderPractice(chip, state, skillChip, svChip);
  render(state, languageChanged);
});

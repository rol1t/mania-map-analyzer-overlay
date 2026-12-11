import { setSize, subscribe } from "./skin-api.js";

import { renderPractice } from "./practice-chip.js";

const chip = document.querySelector(".practice-chip");
const svChip = document.querySelector(".sv-chip");
const skillChip = document.querySelector(".map-skill-chip");
const copy = {
    en: {
        select: "Select a chart", untitled: "Untitled chart", loading: "Analyzing chart…",
        msd: "Chart MSD",
        last: "Last try", failed: "Failed"
    },
    ru: {
        select: "Выберите карту", untitled: "Карта без названия", loading: "Анализ карты…",
        msd: "MSD карты",
        last: "Последняя попытка", failed: "Не пройдена"
    }
};

function numberFormats(language) {
    const format = (min, max) => new Intl.NumberFormat(language, {
        minimumFractionDigits: min, maximumFractionDigits: max, useGrouping: false
    });
    return { rating: format(2, 2), rate: format(0, 2) };
}

const formats = { en: numberFormats("en"), ru: numberFormats("ru") };
const card = document.querySelector(".card");
const elements = Object.fromEntries([...document.querySelectorAll("[id]")].map(node => [node.id, node]));
const missing = "—";
let reportedWidth, reportedHeight;

function setText(id, value) {
    const node = elements[id];
    if (node.textContent !== value) node.textContent = value;
}

const tierSuffix = { low: "--", "mid/low": "-", mid: "", "mid/high": "+", high: "++" };

function renderDan(family, ranks) {
    const rank = ranks.find(entry => entry?.systemId === family + "-dan");
    const full = rank?.value?.trim() || "";
    const level = full.replace(/^(?:([<>])\s*)?(?:Reform|Regular|LN)\s+/i, "$1")
        .replace(/\s+(mid\/low|mid\/high|low|mid|high)$/i, (_, tier) => tierSuffix[tier.toLowerCase()]);
    const id = family + "-level";
    const available = Boolean(level) && level !== "-" && level !== missing;
    elements[family + "-dan"].hidden = !available;
    setText(id, available ? level : "");
    elements[id].title = full;
    elements[id].classList.toggle("compact-level", elements[id].textContent.length > 5);
}

function render(state) {
    const language = state.language === "ru" ? "ru" : "en";
    const words = copy[language];
    const numbers = formats[language];
    const pending = state.analysisPending === true;
    const beatmap = state.beatmap ?? {};
    const difficulty = pending ? {} : state.difficulty ?? {};
    const overall = pending ? undefined : state.skills?.find(skill => skill?.id === "skills.overall");

    document.documentElement.lang = language;
    card.setAttribute("aria-busy", String(pending));
    const fallbackTitle = beatmap.id || beatmap.version ? words.untitled : words.select;
    setText("title", beatmap.title?.trim() || (pending ? words.loading : fallbackTitle));
    setText("subtitle", [beatmap.artist?.trim(), beatmap.version?.trim()].filter(Boolean).join(" · "));

    const keys = Number.isFinite(difficulty.keys) ? difficulty.keys + "K" : "";
    const playback = (label, speed) => label || (Number.isFinite(speed) && speed > 0
        ? ({ 1: "NM", 0.75: "HT", 1.5: "DT" })[speed] || numbers.rate.format(speed) + "×" : "");
    const rate = playback(difficulty.chartModLabel, difficulty.chartRate);
    setText("keys", keys);
    setText("chart-rate", rate);
    elements["chart-rate"].setAttribute("data-speed", rate.split(" ")[0]);
    elements.keys.title = language === "ru" ? "Количество игровых клавиш." : "The number of playable keys.";
    elements["chart-rate"].title = language === "ru" ? "Множитель скорости карты." : "The chart playback speed multiplier.";
    elements.keys.hidden = !keys;
    elements["chart-rate"].hidden = !rate;

    setText("msd-label", words.msd);
    setText("msd", Number.isFinite(overall?.value) ? numbers.rating.format(overall.value) : missing);
    const ranks = pending ? [] : state.ranks ?? [];
    renderDan("rc", ranks);
    renderDan("ln", ranks);

    renderPractice(chip, state, skillChip, svChip);

    const saved = [];
    if (difficulty.performancePassed === false) saved.push(words.failed);
    if (Number.isFinite(difficulty.performanceMsd)) saved.push(numbers.rating.format(difficulty.performanceMsd) + " MSD");
    if (difficulty.performanceDan?.value) saved.push("DAN " + difficulty.performanceDan.value);
    if (Number.isFinite(difficulty.performanceAccuracy)) {
        saved.push(numbers.rating.format((difficulty.performanceDisplayAccuracy ?? difficulty.performanceAccuracy) * 100) + "%");
    }
    if (saved.length && Number.isFinite(difficulty.performanceRate)) saved.push(playback(difficulty.performanceModLabel, difficulty.performanceRate));
    setText("last-label", words.last);
    setText("last-values", saved.join(" · "));
    const hideFooter = saved.length === 0;
    if (elements["last-play"].hidden !== hideFooter) elements["last-play"].hidden = hideFooter;
    // Translated result text can wrap while the footer stays visible.
    reportSize();
}

function reportSize() {
    const bounds = card.getBoundingClientRect();
    const width = Math.ceil(bounds.width), height = Math.ceil(bounds.height);
    if (width === reportedWidth && height === reportedHeight) return;
    reportedWidth = width;
    reportedHeight = height;
    setSize(width, height);
}
new ResizeObserver(reportSize).observe(card);
reportSize();
subscribe(render);

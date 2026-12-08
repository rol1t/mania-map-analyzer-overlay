import { setSize, subscribe } from "./skin-api.js";

const copy = {
    en: {
        select: "Select a chart", untitled: "Untitled chart", loading: "Analyzing chart…",
        msd: "Chart MSD",
        last: "Last play"
    },
    ru: {
        select: "Выберите карту", untitled: "Карта без названия", loading: "Анализ карты…",
        msd: "MSD карты",
        last: "Последняя игра"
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
    const rate = Number.isFinite(difficulty.chartRate) ? numbers.rate.format(difficulty.chartRate) + "×" : "";
    setText("keys", keys);
    setText("chart-rate", rate);
    elements.keys.hidden = !keys;
    elements["chart-rate"].hidden = !rate;

    setText("msd-label", words.msd);
    setText("msd", Number.isFinite(overall?.value) ? numbers.rating.format(overall.value) : missing);
    const ranks = pending ? [] : state.ranks ?? [];
    renderDan("rc", ranks);
    renderDan("ln", ranks);

    const saved = [];
    if (Number.isFinite(difficulty.performanceMsd)) saved.push(numbers.rating.format(difficulty.performanceMsd) + " MSD");
    if (Number.isFinite(difficulty.performanceAccuracy)) saved.push(numbers.rating.format(difficulty.performanceAccuracy * 100) + "%");
    if (saved.length && Number.isFinite(difficulty.performanceRate)) saved.push(numbers.rate.format(difficulty.performanceRate) + "×");
    setText("last-label", words.last);
    setText("last-values", saved.join(" · "));
    const hideFooter = saved.length === 0;
    if (elements["last-play"].hidden !== hideFooter) {
        elements["last-play"].hidden = hideFooter;
        reportSize();
    }
}

function reportSize() {
    setSize(card.offsetWidth, card.offsetHeight);
}
reportSize();
subscribe(render);

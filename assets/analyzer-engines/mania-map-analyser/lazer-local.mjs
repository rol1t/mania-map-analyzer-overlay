import { analyzeEtternaFromText } from "./vendor/js/ett/calc.js";
import { runSunnyEstimatorFromText } from "./vendor/js/estimator/sunnyEstimator.js";
import { rateSevenKeyChart } from "./prism-7k.mjs";
import { calculatePlay } from "./lazer-play.mjs";
import { detectVibro } from "./vibro.mjs";

import { calculate as calculateRice } from "./vendor/js/rework/sunnyAlgorithm.js";
import { calculateLN } from "./vendor/js/rework/sunnyWindowAlgorithm.js";
import { normalizeDifficultyTimeline } from "./normalizer.mjs";

function timeline(graph) {
    const samples = normalizeDifficultyTimeline(graph);
    if (!samples) return null;
    return { durationMs: samples.times.at(-1), points: samples.times.map((timeMs, i) => ({timeMs, value: samples.values[i]})) };
}

export async function rateLocal(input) {
    if (input.simfileDifficulty) {
        const { convertSmSscToOsuText } = await import("./vendor/js/parser/smSscToOsuConverter.js");
        const format = /#NOTEDATA/i.test(input.beatmap) ? "ssc" : "sm";
        try {
            const raw = format === "sm" ? input.beatmap.replace(/^(#NOTES:[ \t]*\r?\n[ \t]*)kb7-single(?=[ \t]*:)/gim, "$1dance-double") : input.beatmap;
            const chart = convertSmSscToOsuText({text:raw, format, difficulty:input.simfileDifficulty, strict:true});
            if (!chart || chart.meta.keys !== input.keyCount) return {chart:null};
            input = {...input, beatmap:chart.osuText};
        } catch { return {chart:null}; }
    }
    const sunny = runSunnyEstimatorFromText(input.beatmap, { speedRate: input.rate, extendedEstimationRange: true, withGraph: input.includeTimeline === true });
    const keys = sunny.columnCount;
    const etterna = keys !== 7 || !input.chartOnly
        ? await analyzeEtternaFromText(input.beatmap, { musicRate: input.rate }) : null;
    const values = keys === 7 ? await rateSevenKeyChart(input.beatmap, input.rate, {}, input.mods) : etterna.values;
    const skills = Object.entries(values ?? {}).filter(([key, value]) => Number.isFinite(value) && (key !== "ln" || value > 0))
        .map(([key, value]) => ({
            id: "skills." + key.toLowerCase(), label: key === "ln" ? "LN" : key[0].toUpperCase() + key.slice(1),
            value, valueLabel: value.toFixed(2), normalizedValue: Math.min(1, value / 50)
        }));
    const [rc, ln] = sunny.estDiff.split(" || ");
    const useLn = Boolean(ln) && sunny.lnRatio >= (keys === 7 ? 0.375 : 0.45);
    const ranks = [];
    for (const [family, label] of [["rc", rc], ["ln", ln]]) {
        if (label && !label.includes("Unknown")) ranks.push({ systemId: family + "-dan", label: family.toUpperCase() + " DAN",
            value: label, isPrimary: (family === "ln") === useLn });
    }
    const chart = { keys, holdRatio: sunny.lnRatio, rating: { skills, ranks } };
    if (input.includeTimeline) {
        const hasHolds = sunny.lnRatio > 0;
        const rice = hasHolds ? calculateRice(input.beatmap, input.rate, null, "HO", {withGraph: true})?.graph : sunny.graph;
        chart.riceTimeline = timeline(rice);
        if (hasHolds) chart.lnTimeline = timeline(calculateLN(input.beatmap, input.rate, null, null,
            {withGraph: true, enableAnalyzeLN: true})?.graph);
    }
    if (input.chartOnly) return { chart };
    chart.vibro = detectVibro(input.beatmap, input.rate, etterna.metadata, sunny.star > 5, etterna.values, keys);
    const play = await calculatePlay({ ...input, keyCount: keys, holdRatio: chart.holdRatio,
        calculatorUrl: new URL("./vendor/js/ett/calc.js", import.meta.url).href });
    return { ...play, chart };
}

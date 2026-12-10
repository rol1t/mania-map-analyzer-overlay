import { analyzeEtternaFromText } from "./vendor/js/ett/calc.js";
import { runSunnyEstimatorFromText } from "./vendor/js/estimator/sunnyEstimator.js";
import { OsuFileParser } from "./vendor/js/parser/osuFileParser.js";
import { detectVibro, hasJackProfile } from "./vibro.mjs";

const skills = ["Stream", "Jumpstream", "Handstream", "Stamina", "JackSpeed", "Chordjack", "Technical"];

import { analyzeScrollVelocity } from "./scroll-velocity.mjs";
import { rateSevenKeyChart } from "./prism-7k.mjs";

export async function ratePractice(input) {
    const scrollVelocity = analyzeScrollVelocity(input.beatmap, input.rate);
    const practice = await analyzeDemands(input);
    return { practice: { ...practice, scrollVelocity } };
}

async function analyzeDemands(input) {
    if (/vibro/i.test(input.beatmap)) {
        const chart = new OsuFileParser(input.beatmap);
        chart.process();
        const named = detectVibro(input.beatmap, input.rate, chart.metaData, false, null, chart.columnCount);
        if (named) return { vibro: named };
    }
    const options = { musicRate: input.rate, scoreGoal: 0.93 };
    const base = await analyzeEtternaFromText(input.beatmap, options);
    let vibro = null;
    if (hasJackProfile(base.values)) {
        let star;
        try {
            star = runSunnyEstimatorFromText(input.beatmap, { speedRate: input.rate }).star;
        } catch (error) {
            // Some installed difficulties are readable by MinaCalc but have no Sunny estimate.
            if (error.message !== "Beatmap parse failed") throw error;
            return { msd: base.values.Overall || null };
        }
        vibro = detectVibro(input.beatmap, input.rate, base.metadata, star > 5, base.values, base.keycount);
    }
    let msd = base.junkFile ? null : base.values.Overall || null;
    if (base.keycount === 7) msd = (await rateSevenKeyChart(input.beatmap, input.rate, {}, []))?.overall ?? null;
    if (vibro || base.keycount !== 4) return { vibro, msd };
    const chart = await analyzeEtternaFromText(input.beatmap, { ...options, etternaVersion: "0.75.0" });
    const values = skills.map(name => chart.values[name]);
    return { msd, skills: !chart.junkFile && values.every(v => Number.isFinite(v) && v >= 0) &&
        values.some(v => v > 0) ? values : null };
}

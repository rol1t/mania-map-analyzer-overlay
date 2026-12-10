import { normalizedScoreForPlay, normalizedWifeFromReplay, ratePlay, scoreGoalForPlay, scoreGoalFromReplay } from "./score-performance.mjs";

// MinaCalc's native enum order after Overall. Stored with the play for profile calculation.
const skills = ["Stream", "Jumpstream", "Handstream", "Stamina", "JackSpeed", "Chordjack", "Technical"];

async function calculateProfile(calculate, data, wife) {
    // Cap only the native solver input. The rate PB uses the uncapped Wife%.
    try {
        const { values, junkFile } = await calculate(data.beatmap, {
            musicRate: data.rate, scoreGoal: Math.min(wife, 0.965), etternaVersion: "0.75.0",
        });
        if (!junkFile && values?.Overall > 0 && skills.every(name => Number.isFinite(values[name]) && values[name] >= 0)) {
            return { wife, overall: values.Overall, skills: skills.map(name => values[name]) };
        }
    } catch (error) {
        if (error.code !== "minacalc-aborted") throw error;
        // A chart rejected by calc 527 can still have a valid play MSD from the other engine.
    }
    return null;
}

export async function calculatePlay(data) {
    const replayWife = normalizedWifeFromReplay(data.offsets);
    const replayGoal = scoreGoalFromReplay(data.offsets, replayWife);
    const estimated = replayGoal === null ? normalizedScoreForPlay(data) : null;
    const goal = replayGoal ?? scoreGoalForPlay(data, estimated);
    const wife = replayWife ?? estimated;
    const eligible = data.keyCount === 4 && wife > 0 && wife <= 1;
    if (goal === null && !eligible) return null;
    const { analyzeEtternaFromText } = await import(data.calculatorUrl);
    const options = { musicRate: data.rate };
    const msd = await ratePlay(analyzeEtternaFromText, data.beatmap, options, goal);
    const profile = eligible ? await calculateProfile(analyzeEtternaFromText, data, wife) : null;
    return msd === null && profile === null ? null : { msd, usedReplay: replayGoal !== null, profile };
}

import { ratePlay, scoreGoalForPlay, scoreGoalFromReplay } from "./score-performance.mjs";

export async function calculatePlay(data) {
    const replayGoal = scoreGoalFromReplay(data.offsets);
    const goal = replayGoal ?? scoreGoalForPlay(data);
    if (goal === null) {
        return null;
    }

    const { analyzeEtternaFromText } = await import(data.calculatorUrl);
    const msd = await ratePlay(analyzeEtternaFromText, data.beatmap, { musicRate: data.rate }, goal);
    return msd === null ? null : { msd, usedReplay: replayGoal !== null };
}

import { ratePlay, scoreGoalForPlay, scoreGoalFromReplay } from "./score-performance.mjs";

export async function calculatePlay(data) {
    const goal = scoreGoalFromReplay(data.offsets) ?? scoreGoalForPlay(data);
    if (goal === null) {
        return null;
    }

    const { analyzeEtternaFromText } = await import(data.calculatorUrl);
    return ratePlay(analyzeEtternaFromText, data.beatmap, { musicRate: data.rate }, goal);
}

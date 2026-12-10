import {
    WIFE_ACCURACY_COEFFICIENTS,
    WIFE_BASIS_POWERS,
    WIFE_HOLD_ANCHORS,
    WIFE_ORDINAL_COEFFICIENTS,
} from "./tracker-wifescore-coefficients.mjs";

const WIFE_MISS = -2.75;
const MINACALC_BASELINE = 0.93;
const MINACALC_CAP = 0.965;
const MAX_GOAL = 0.9975;
const LAZER_MODS = new Set(["DA", "IN", "CS", "HO", "NR", "WU", "WD", "AS", "MU"]);

function wifePoints(offset) {
    if (offset <= 5) return 1;
    if (offset >= 180) return WIFE_MISS;
    if (offset > 65) return WIFE_MISS * (offset - 65) / 115;

    const x = (65 - offset) / 22.7;
    const t = 1 / (1 + 0.3275911 * x);
    const poly = ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t;
    return 1 - poly * Math.exp(-x * x);
}

export function normalizedWifeFromReplay(offsets) {
    if (!Array.isArray(offsets) || offsets.length === 0) return null;
    const points = offsets.reduce((total, offset) => total + (offset === null ? WIFE_MISS : wifePoints(Math.abs(offset))), 0);
    return points / offsets.length;
}

export function scoreGoalFromReplay(offsets, wife = normalizedWifeFromReplay(offsets)) {
    if (!Number.isFinite(wife)) return null;
    const goal = roundedGoal(wife, MAX_GOAL);
    return goal > 0.8 ? goal : null;
}

function pressGoal(accuracy, counts, total, { od, rate, holdRatio, client, classic, windowScale }) {
    const maxWindow = classic ? 16 : od > 5
        ? 19.4 + (13.9 - 19.4) * (od - 5) / 5
        : 19.4 + (19.4 - 22.4) * (od - 5) / 5;
    const windows = [maxWindow, ...[64, 97, 127, 151].map(value => value - 3 * od)]
        .map(value => (Math.floor(value * rate * windowScale) + 0.5) / rate);
    const bandValues = windows.map((end, index) => {
        const start = windows[index - 1] ?? 0;
        const step = (end - start) / 96;
        let sum = 0;
        for (let sample = 0; sample < 96; sample++) {
            sum += wifePoints(start + (sample + 0.5) * step);
        }
        return sum / 96;
    });
    bandValues.push(WIFE_MISS);

    const segment = holdRatio > 0.5 ? 2 : holdRatio > 0.15 ? 1 : 0;
    const fraction = (holdRatio - WIFE_HOLD_ANCHORS[segment]) /
        (WIFE_HOLD_ANCHORS[segment + 1] - WIFE_HOLD_ANCHORS[segment]);
    const group = client === "stable" ? 0 : 1;
    const rows = total ? WIFE_ORDINAL_COEFFICIENTS : WIFE_ACCURACY_COEFFICIENTS;
    const startRow = total ? (segment === 0 ? 0 : group * 3 + segment) : group * 4 + segment;
    const endRow = total ? group * 3 + segment + 1 : startRow + 1;
    let belowThreshold = total ? total - counts[0] : 0;
    let loss = 0;
    for (let band = 0; band < 5; band++) {
        const share = total ? belowThreshold / total : 1 - accuracy;
        const cost = Math.max(0, bandValues[band] - bandValues[band + 1]);
        WIFE_BASIS_POWERS.forEach((power, index) => {
            const k = band * WIFE_BASIS_POWERS.length + index;
            const weight = (1 - fraction) * rows[startRow][k] + fraction * rows[endRow][k];
            loss += weight * cost * Math.pow(share, power);
        });
        if (total) belowThreshold -= counts[band + 1];
    }

    let goal = bandValues[0] - loss;
    // For tap charts the reported judgements bound the possible Wife3 value.
    if (total && holdRatio === 0) {
        let minimum = counts[5] * WIFE_MISS;
        let maximum = minimum;
        for (let band = 0; band < 5; band++) {
            minimum += counts[band] * wifePoints(windows[band]);
            maximum += counts[band] * wifePoints(windows[band - 1] ?? 0);
        }
        goal = Math.max(minimum / total, Math.min(maximum / total, goal));
    }
    return goal;
}

function judgementTotal(counts) {
    const validCounts = Array.isArray(counts) && counts.length === 6 &&
        counts.every(count => Number.isSafeInteger(count) && count >= 0);
    return validCounts ? counts.reduce((sum, count) => sum + count, 0) : 0;
}

export function normalizedScoreForPlay({ accuracy, counts, client, mods = [], keyCount, holdRatio, od, rate }) {
    if (!Number.isFinite(accuracy) || accuracy <= 0 || accuracy > 1 || !Number.isFinite(rate) || rate <= 0) return null;
    const total = judgementTotal(counts);
    holdRatio = Number.isFinite(holdRatio) ? Math.max(0, Math.min(1, holdRatio)) : 0;
    if (!client && mods.some(mod => LAZER_MODS.has(mod))) client = "lazer";

    if (keyCount >= 6 && keyCount <= 8) {
        const weights = [305, 300, 200, 100, 50, 0];
        const scoreV2 = total ? counts.reduce((sum, count, index) => sum + count * weights[index], 0) / (305 * total) : accuracy;
        const missScale = client === "lazer" ? 1 + 0.41 * Math.max(0, holdRatio - 0.06) : 1;
        return 1 - (1 - scoreV2) * missScale;
    }

    const scoreV2 = mods.includes("SV2") || mods.includes("V2");
    const profiles = scoreV2 ? ["stable-scorev2"] : ["stable", "lazer"].includes(client) ? [client] : ["stable", "lazer"];
    const baseOd = Number.isFinite(od) ? Math.max(0, Math.min(10, od)) : 8;
    const windowScale = (mods.includes("EZ") ? 1.4 : 1) / (mods.includes("HR") ? 1.4 : 1);
    const predictions = profiles.map(profile => pressGoal(accuracy, counts, total, {
        od: baseOd, rate, holdRatio, client: profile, windowScale,
        classic: !scoreV2 && (profile === "stable" || mods.includes("CL")),
    }));
    return Math.min(...predictions);
}

export function scoreGoalForPlay(data, normalized = normalizedScoreForPlay(data)) {
    if (!Number.isFinite(normalized)) return null;
    const multiKey = data.keyCount >= 6 && data.keyCount <= 8;
    const goal = roundedGoal(normalized, multiKey || judgementTotal(data.counts) > 0 ? MAX_GOAL : MINACALC_CAP);
    return goal > (multiKey ? 0.9 : 0.8) ? goal : null;
}

function roundedGoal(goal, cap) {
    return Math.round(Math.min(goal, cap) * 10000) / 10000;
}

export async function ratePlay(calculate, rawText, options, goal) {
    if (!Number.isFinite(goal)) return null;
    const result = await calculate(rawText, { ...options, scoreGoal: Math.min(goal, MINACALC_CAP) });
    const rating = result.values?.Overall;
    if (result.junkFile || !Number.isFinite(rating) || rating <= 0) return null;
    if (goal <= MINACALC_CAP) return rating;

    // The MinaCalc solver caps its target at 96.5%. Extend the high end
    // using the chart's growth between the 93% and 96.5% anchors.
    const base = (await calculate(rawText, { ...options, scoreGoal: MINACALC_BASELINE })).values?.Overall;
    const growth = base > 0 ? Math.max(1, Math.min(rating / base, 1.2)) : 1;
    return rating * Math.pow(growth, (goal - MINACALC_CAP) / (MINACALC_CAP - MINACALC_BASELINE));
}

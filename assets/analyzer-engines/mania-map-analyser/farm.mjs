import { Beatmap, Difficulty } from "./vendor/rosu-pp-4.0.1/rosu.mjs";
import { runSunnyEstimatorFromText } from "./vendor/js/estimator/sunnyEstimator.js";
import { ratePractice } from "./practice.mjs";

export async function rateFarm(input) {
    const map = new Beatmap(input.beatmap);
    try {
        if (map.mode !== 3 || map.isSuspicious()) return { practice: { farm: [] } };
        const variants = [];
        let normal;
        for (const [rate, mods] of [[1, 0], [0.75, 256], [1.5, 576]]) {
            const { practice } = await ratePractice({ ...input, rate });
            if (rate === 1) normal = practice;
            if (practice.vibro || !(practice.msd > 0)) continue;
            const calculator = new Difficulty({ mods, clockRate: rate });
            try {
                const attrs = calculator.calculate(map);
                try {
                    const sunny = runSunnyEstimatorFromText(input.beatmap, { speedRate: rate, extendedEstimationRange: true });
                    const [rc, ln] = sunny.estDiff.split(" || ");
                    variants.push({ rate, stars: attrs.stars, objects: attrs.nObjects, holds: attrs.nHoldNotes ?? 0,
                        rc, ln, holdRatio: sunny.lnRatio, data: practice });
                } finally {
                    attrs.free();
                }
            } finally {
                calculator.free();
            }
        }
        return { practice: { ...normal, farm: variants } };
    } finally {
        map.free();
    }
}

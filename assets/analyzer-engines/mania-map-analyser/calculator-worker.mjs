const calculators = {
    play: () => import("./lazer-local.mjs").then(module => module.rateLocal),
    practice: () => import("./practice.mjs").then(module => module.ratePractice),
    farm: () => import("./farm.mjs").then(module => module.rateFarm)
};

globalThis.addEventListener("message", async ({ data: { revision, job } }) => {
    let calculate;
    try {
        calculate = await calculators[job.mode]();
    } catch {
        globalThis.postMessage({ revision, error: "unavailable" });
        return;
    }

    try {
        globalThis.postMessage({ revision, result: await calculate(job.input) ?? null });
    } catch {
        globalThis.postMessage({ revision, error: "calculation" });
    }
});

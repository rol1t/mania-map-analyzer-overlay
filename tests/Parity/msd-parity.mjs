import assert from "node:assert/strict";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { calculatePlay } from "../../assets/analyzer-engines/mania-map-analyser/lazer-play.mjs";
import { createConfigureRequest, createAnalyzeRequest } from "../../assets/analyzer-engines/mania-map-analyser/protocol.mjs";
import { cases, notesFor, osuText } from "./msd-fixtures.mjs";

if (!process.argv[2]) throw new Error("Pass the path to the pinned ManiaMapAnalyser addon directory.");
const baseUrl = pathToFileURL(path.resolve(process.argv[2]) + path.sep);
const calculatorUrl = new URL("js/ett/calc.js", baseUrl).href;
let receive;
globalThis.addEventListener = (_, listener) => { receive = listener; };
await import("../../assets/analyzer-engines/mania-map-analyser/worker.mjs");

async function request(message) {
    return new Promise((resolve, reject) => {
        const timeout = setTimeout(() => reject(new Error("No worker response to " + message.type)), 15000);
        globalThis.postMessage = reply => {
            clearTimeout(timeout);
            if (reply.error) reject(new Error(JSON.stringify(reply.error)));
            else resolve(reply);
        };
        receive({ data: message });
    });
}

function check(label, actual, expected) {
    assert.ok(Number.isFinite(actual) && Math.abs(actual - expected) <= 0.1,
        label + ": expected " + expected + " ±0.1 MSD, got " + actual);
}

await request(createConfigureRequest({ baseUrl: baseUrl.href }));
for (const fixture of cases) {
    const { pattern, rate, counts, offsets } = fixture;
    const rawText = osuText(notesFor(pattern));
    const weights = [305, 300, 200, 100, 50, 0];
    const accuracy = counts.reduce((sum, count, i) => sum + count * weights[i], 0) / (256 * 305);
    const label = pattern + " " + rate + "x";
    const response = await request(createAnalyzeRequest({
        rawText, rate, requestedAlgorithm: "Sunny",
        options: { withEtterna: true, finalClient: "lazer", finalJudgements: counts, finalAccuracy: accuracy },
    }));
    check(label + " chart", response.analysis.metrics["skills.overall"]?.value, fixture.chartMsd);
    if (!offsets || !fixture.usedReplay) {
        check(label + " tosu play", response.analysis.metrics["score.msd"]?.value, fixture.playMsd);
    }
    const play = await calculatePlay({
        calculatorUrl, beatmap: rawText, keyCount: 4, holdRatio: 0, client: "lazer", od: 8,
        rate, counts, accuracy, offsets,
    });
    check(label + " lazer play", play?.msd, fixture.playMsd);
    assert.equal(play.usedReplay, fixture.usedReplay, label);
    console.log(label + " passed (chart " + fixture.chartMsd + ", play " + play.msd.toFixed(5) + ")");
}

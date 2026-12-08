import assert from "node:assert/strict";
import path from "node:path";
import { readFile } from "node:fs/promises";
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

// Exercise the worker's Etterna converter and Prism asset on the same seven
// columns as an osu!mania chart. Node's fetch cannot open local file URLs.
const wasmUrl = new URL("../../assets/analyzer-engines/mania-map-analyser/prism-7k.wasm", import.meta.url);
const originalFetch = globalThis.fetch;
globalThis.fetch = (url, ...args) => String(url) === wasmUrl.href
    ? readFile(wasmUrl).then(bytes => new Response(bytes))
    : originalFetch(url, ...args);
const steps = Array.from({ length: 128 }, (_, i) => i % 7);
const measures = Array.from({ length: 16 }, (_, i) => steps.slice(i * 8, i * 8 + 8)
    .map(column => "0".repeat(column) + "1" + "0".repeat(6 - column)).join("\n")).join("\n,\n");
const sm = "#TITLE:Fixture;\n#BPMS:0=150;\n#NOTES:\nkb7-single:\n:\nChallenge:\n10:\n0,0,0,0,0:\n" + measures + "\n;\n";
const osu = "osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:7\nOverallDifficulty:9\n"
    + "[TimingPoints]\n0,400,4,1,0,0,1,0\n[HitObjects]\n"
    + steps.map((column, i) => Math.floor((column + 0.5) * 512 / 7) + ",192," + i * 200 + ",1,0,0:0:0:0:").join("\n");
async function chartMetrics(rawText, options) {
    const response = await request(createAnalyzeRequest({ rawText, rate: 1.2, requestedAlgorithm: "Sunny", options }));
    return response.analysis.metrics;
}
const direct = await chartMetrics(osu, {});
const converted = await chartMetrics(sm, { etternaChartDifficulty: "Challenge" });
assert.equal(converted["difficulty.keys"].value, 7);
assert.equal(converted["difficulty.msdProvider"].value, "Prism 0.26");
for (const axis of ["overall", "chordstream", "bracket", "jack", "technical", "delay"]) {
    const id = "skills." + axis;
    check("Etterna 7K " + axis, converted[id].value, direct[id].value);
}
assert.equal(converted["skills.ln"].value, null);
console.log("7K Etterna and osu!mania chart skills match at 1.2x");

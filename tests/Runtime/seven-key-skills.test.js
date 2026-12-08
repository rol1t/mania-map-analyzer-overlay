const assert = require("node:assert/strict");
const { readFile } = require("node:fs/promises");
const test = require("node:test");

const engine = "../../assets/analyzer-engines/mania-map-analyser/";

function chart(keys, holds) {
    const notes = Array.from({ length: 360 }, (_, i) => {
        const column = (i * 5 + Math.floor(i / 8)) % keys;
        const x = Math.floor((column + 0.5) * 512 / keys);
        const time = 1000 + i * 125;
        return holds ? `${x},192,${time},128,0,${time + 205}:0:0:0:0:` : `${x},192,${time},1,0,0:0:0:0:`;
    });
    return `osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:${keys}\nOverallDifficulty:8\n`
        + "[TimingPoints]\n0,500,4,2,0,100,1,0\n[HitObjects]\n" + notes.join("\n");
}

test("packaged Prism rates 7K rice and LN at the selected speed", async t => {
    t.mock.method(globalThis, "fetch", async url => new Response(await readFile(url)));
    const { rateSevenKeyChart } = await import(engine + "prism-7k.mjs");
    const rice = chart(7, false);
    const base = await rateSevenKeyChart(rice, 1);
    assert.deepEqual(Object.keys(base), ["overall", "chordstream", "bracket", "jack", "technical", "delay"]);
    for (const value of Object.values(base)) assert.ok(Number.isFinite(value) && value >= 0);
    assert.ok((await rateSevenKeyChart(rice, 1.2)).overall > base.overall);
    assert.deepEqual(await rateSevenKeyChart(rice, 1), base);
    assert.ok((await rateSevenKeyChart(chart(7, true), 1)).ln > 0);
    assert.equal(await rateSevenKeyChart(chart(4, false), 1), null);
    await assert.rejects(rateSevenKeyChart(rice, 1, {}, ["HO"]), /modifiers/);
});

test("switching key modes selects their rating source and axes", async () => {
    const { normalizePipelineResult } = await import(engine + "normalizer.mjs");
    const mina = { Overall: 10, Stream: 9, Jumpstream: 8, Handstream: 7, Stamina: 6, JackSpeed: 5, Chordjack: 4, Technical: 3 };
    const prism = { overall: 18, chordstream: 17, bracket: 16, jack: 15, technical: 14, delay: 0 };
    function normalize(keys, sevenKeySkills) {
        const result = { parsedSummary: { columnCount: keys }, ettResult: { values: mina } };
        return normalizePipelineResult(result, { sevenKeySkills }).analysis.metrics;
    }
    const seven = normalize(7, prism);
    assert.equal(seven["difficulty.msdProvider"].value, "Prism 0.26");
    for (const [key, value] of Object.entries(prism)) assert.equal(seven["skills." + key].value, value);
    for (const key of ["stream", "jumpstream", "handstream", "stamina", "jackspeed", "chordjack", "ln"]) {
        assert.equal(seven["skills." + key].value, null);
    }
    const unavailable = normalize(7, null);
    assert.equal(unavailable["skills.overall"].value, null);
    assert.equal(unavailable["difficulty.msdProvider"].value, null);
    const four = normalize(4, null);
    assert.equal(four["difficulty.msdProvider"].value, "MinaCalc");
    for (const [key, value] of Object.entries(mina)) assert.equal(four["skills." + key.toLowerCase()].value, value);
    assert.equal(four["skills.delay"].value, null);
});

import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { rateLocal } from "../../assets/analyzer-engines/mania-map-analyser/lazer-local.mjs";
import { analyzeEtternaFromText } from "../../assets/analyzer-engines/mania-map-analyser/vendor/js/ett/calc.js";
import { cases, notesFor, osuText } from "../Parity/msd-fixtures.mjs";

test("packaged calculators rate charts and plays without network access", async () => {
    const original = globalThis.fetch;
    // Node supplies the local Prism WASM fixture. Any HTTP request fails the test.
    globalThis.fetch = async url => {
        assert.equal(new URL(url).protocol, "file:");
        return new Response(await readFile(url));
    };
    try {
        for (const fixture of cases) {
            const input = { beatmap: osuText(notesFor(fixture.pattern)), rate: fixture.rate, counts: fixture.counts,
                offsets: fixture.offsets, accuracy: 0.98, od: 8, client: "lazer", mods: [] };
            const result = await rateLocal(input);
            assert.ok(Math.abs(result.msd - fixture.playMsd) <= 0.1);
            assert.equal(result.usedReplay, fixture.usedReplay);
            assert.equal(result.profile.skills.length, 7);
            const overall = result.chart.rating.skills.find(skill => skill.id === "skills.overall");
            assert.ok(Math.abs(overall.value - fixture.chartMsd) <= 0.1);
            assert.equal(result.chart.rating.ranks.find(rank => rank.isPrimary).systemId, "rc-dan");
        }
        const seven = await rateLocal({ beatmap: osuText(notesFor("stream")).replace("CircleSize:4", "CircleSize:7"),
            chartOnly: true, rate: 1, mods: [] });
        assert.ok(seven.chart.rating.skills.some(skill => skill.id === "skills.bracket"));
        assert.equal(seven.chart.rating.skills.some(skill => skill.id === "skills.stream"), false);
    } finally {
        globalThis.fetch = original;
    }
});

test("4K profile preserves Wife percentages above the solver cap and stores native play SSRs", async () => {
    const chart = osuText(notesFor("chords"));
    const data = { beatmap: chart, rate: 1, counts: [256, 0, 0, 0, 0, 0], accuracy: 1, od: 8, client: "lazer", mods: [] };
    const perfect = await rateLocal({ ...data, offsets: Array(256).fill(0) });
    const nearPerfect = await rateLocal({ ...data, offsets: Array(256).fill(12) });
    assert.equal(perfect.profile.wife, 1);
    assert.ok(nearPerfect.profile.wife < 1 && nearPerfect.profile.wife > 0.965);
    const { values } = await analyzeEtternaFromText(chart, { musicRate: 1, scoreGoal: 0.965, etternaVersion: "0.75.0" });
    assert.equal(perfect.profile.overall, values.Overall);
    assert.deepEqual(nearPerfect.profile.skills, perfect.profile.skills);
    assert.deepEqual(perfect.profile.skills, ["Stream","Jumpstream","Handstream","Stamina","JackSpeed","Chordjack","Technical"].map(k => values[k]));
});

test("the replay calculation carries vibro into DAN scoring", async () => {
    const input = {rate: 1, counts: [256, 0, 0, 0, 0, 0], accuracy: 1, od: 8, client: "lazer", mods: []};
    const beatmap = osuText(notesFor("stream"));
    const regular = await rateLocal({...input, beatmap});
    const named = await rateLocal({...input, beatmap: beatmap.replace("MinaCalc parity", "arpia97's Vibro Anthology")});
    assert.equal(regular.chart.vibro, null);
    assert.ok(named.chart.vibro);
    assert.equal(named.msd, regular.msd);
    const jacks = Array.from({length: 320}, (_, i) => ({time: 1000 + Math.floor(i/2)*38, column: i%2}));
    const unnamed = await rateLocal({...input, beatmap: osuText(jacks)});
    assert.ok(unnamed.chart.vibro?.laneKps > 20);
});

test("widget timelines follow playback rate and separate rice from long notes", async () => {
    const rice = osuText(notesFor("stream"));
    const mixed = rice.replace(/^(\d+,192,)(\d+),1,0,0:0:0:0:$/gm, (note, prefix, time) =>
        Number(time) % 2 ? note : prefix + time + ",128,0," + (Number(time) + 350) + ":0:0:0:0:");
    const rate = async (beatmap, speed, includeTimeline) =>
        (await rateLocal({ beatmap, chartOnly: true, rate: speed, mods: [], includeTimeline })).chart;
    const chart = await rate(rice, 1, true);
    const faster = await rate(rice, 1.5, true);
    const holds = await rate(mixed, 1, true);
    for (const curve of [chart.riceTimeline, faster.riceTimeline, holds.riceTimeline, holds.lnTimeline]) {
        assert.ok(curve.points.length > 2 && curve.points.length <= 2048);
        assert.ok(curve.points.some(p => p.value > 0));
        assert.ok(curve.points.every((p, i, points) => Number.isFinite(p.value) && (i === 0 || p.timeMs > points[i-1].timeMs)));
        assert.equal(curve.durationMs, curve.points.at(-1).timeMs);
    }
    assert.ok(Math.abs(faster.riceTimeline.durationMs * 1.5 - chart.riceTimeline.durationMs) < 200);
    assert.ok(!chart.lnTimeline);
    assert.notDeepEqual(holds.riceTimeline, holds.lnTimeline);
    assert.deepEqual((await rate(rice, 1, false)), { keys: chart.keys, holdRatio: chart.holdRatio, rating: chart.rating });
});

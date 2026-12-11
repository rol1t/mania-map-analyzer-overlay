import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { detectVibro } from "../../assets/analyzer-engines/mania-map-analyser/vibro.mjs";
import { ratePractice } from "../../assets/analyzer-engines/mania-map-analyser/practice.mjs";
import { analyzeScrollVelocity } from "../../assets/analyzer-engines/mania-map-analyser/scroll-velocity.mjs";
import { normalizePipelineResult } from "../../assets/analyzer-engines/mania-map-analyser/normalizer.mjs";
import { notesFor, osuText } from "../Parity/msd-fixtures.mjs";

const trill = Array.from({length: 61}, (_, i) => [0, 1].map(column => ({time: i * 100, column}))).flat();
const chart = osuText(trill).replace("MinaCalc parity", "ViBro test");
test("vibro counts repeated physical keys and chords in real seconds at the selected rate", async () => {
    for (const rate of [1, 1.5, 2]) {
        const result = await ratePractice({beatmap: chart, rate});
        assert.deepEqual(result.practice.vibro, {targetKps: 20 * rate, laneKps: 10 * rate});
    }
    const lookup = detectVibro(osuText(trill.concat(trill)), 1, {}, true, {Overall: 20, JackSpeed: 19}, 4);
    assert.deepEqual(lookup, {targetKps:20, laneKps:10});
    assert.equal(detectVibro(chart, 1, {}, false, {Overall:20, JackSpeed:20}, 4), null);
    assert.deepEqual(detectVibro(osuText(trill.slice(0, 6)), 1, {Version:"vibro"}, false, {}, 4),
        {targetKps:null, laneKps:null});
});

test("headless publishes the same target and omits it after changing to a regular map", () => {
    const result = {parsedSummary:{metadata:{Title:"Vibro"}, columnCount:4}};
    const metrics = normalizePipelineResult(result, {rawText:chart,speedRate:1}).analysis.metrics;
    assert.equal(metrics["pattern.vibro"].value, 1);
    assert.equal(metrics["pattern.vibro.targetKps"].value, 20);
    result.parsedSummary.metadata = {};
    const next = normalizePipelineResult(result, {rawText:chart}).analysis.metrics;
    assert.equal(next["pattern.vibro"].value, 0);
    assert.equal(next["pattern.vibro.targetKps"].value, null);
});

test("fast repeated chords distinguish sustained vibro from a brief burst and a changing chordstream", async () => {
    const notes = Array.from({length: 160}, (_, i) => [0, 1].map(column => ({time: i * 38, column}))).flat();
    const raw = osuText(notes);
    const profile = {Overall: 40, JackSpeed: 31, Chordjack: 39};
    assert.ok((await ratePractice({beatmap: raw, rate: 1})).practice.vibro?.laneKps > 20);
    assert.equal(detectVibro(raw, 0.5, {}, true, profile, 4), null);
    const burst = osuText(notes.slice(0, 40));
    assert.equal(detectVibro(burst, 1, {}, true, profile, 4), null);
    const changing = notes.map((note, i) => ({...note, column: (note.column + Math.floor(i / 2)) % 4}));
    assert.equal(detectVibro(osuText(changing), 1, {}, true, profile, 4), null);
});

test("practice demands use seven native 4K skills only on ordinary 4K charts", async () => {
    const beatmap = osuText(notesFor("stream"));
    const ordinary = await ratePractice({beatmap,rate:1});
    assert.equal(ordinary.practice.skills.length, 7);
    assert.ok(ordinary.practice.skills.some(n => n > 0));
    const original = globalThis.fetch;
    globalThis.fetch = async url => { assert.equal(url.protocol,"file:"); return new Response(await readFile(url)); };
    try {
        const seven = await ratePractice({beatmap:beatmap.replace("CircleSize:4","CircleSize:7"),rate:1});
        assert.equal(seven.practice.skills, undefined);
        assert.ok(seven.practice.msd > 0);
    } finally { globalThis.fetch = original; }
});

test("the skin switches from personal guidance to vibro and clears both while loading", async () => {
    const {renderPractice} = await import("../../assets/overlay/runtime/practice-chip.js");
    const chip = {dataset:{}};
    const difficulty = {practice:{tier:"passable",skill:"JackSpeed"}};
    renderPractice(chip, {difficulty});
    assert.equal(chip.textContent, "Challenging");
    difficulty.vibro = {targetKps:24,laneKps:12};
    renderPractice(chip, {difficulty, language:"ru"});
    assert.match(chip.textContent, /цель 24 KPS/);
    assert.match(chip.title, /12 KPS/);
    assert.equal(chip.dataset.tier, "vibro");
    renderPractice(chip, {difficulty, analysisPending:true});
    assert.equal(chip.hidden, true);
    assert.equal(chip.textContent, "");
    renderPractice(chip, {difficulty:{vibro:{targetKps:null,laneKps:null}}});
    assert.equal(chip.hidden, false);
    assert.doesNotMatch(chip.textContent, /KPS/);
});

const svPoint = (time, multiplier) => `${time},${-100 / multiplier},4,2,1,100,0,0`;
const svChart = (points, times) => osuText(times.map(time => ({time, column: 0})))
    .replace("[HitObjects]", points.join("\n") + "\n\n[HitObjects]");

test("SV counts effective speed changes inside play, applying simultaneous BPM and SV together", () => {
    const points = [svPoint(500, 2), svPoint(2000, 1), "2000,250,4,2,1,100,1,0", svPoint(9000, 6)];
    assert.deepEqual(analyzeScrollVelocity(svChart(points, [1000, 8000])), {level: "none", changes: 0, spread: 1});
    assert.equal(analyzeScrollVelocity("[TimingPoints]\n0,500"), null);
});

test("SV spread stays a JSON number when gimmick BPM stops overflow the speed ratio", async () => {
    const points = ["1000,1E+308,4,2,1,100,1,0", "1100,0.01,4,2,1,100,1,0", "1200,500,4,2,1,100,1,0"];
    const beatmap = svChart(points, [500, 3000]);
    const {practice} = JSON.parse(JSON.stringify(await ratePractice({beatmap, rate: 1})));
    assert.equal(practice.scrollVelocity.spread, Number.MAX_VALUE);
    assert.equal(practice.scrollVelocity.changes, 3);
});

test("SV grades the approaches affected by a pulse sequence in both analysis paths", async () => {
    const starts = Array.from({length: 12}, (_, i) => 2000 + i * 800);
    const pulses = starts.flatMap(t => [svPoint(t, 8), svPoint(t + 100, 1)]);
    // Identical timing points. Move each note relative to its pulse to change what the player reads.
    for (const [level, offsets] of [
        ["light", [600]],                        // all pulses finish before the notes approach
        ["hard", [100, 200]],                    // the same pair of visible shapes repeats
        ["memory-like", [300, 100, 400, 200, 100, 300, 400, 100, 200, 300, 100, 400]],
    ]) {
        const times = [1000, ...starts.map((t, i) => t + offsets[i % offsets.length]), 12000];
        const beatmap = svChart(pulses, times);
        const expected = {level, changes: 24, spread: 8};
        assert.deepEqual((await ratePractice({beatmap, rate: 1})).practice.scrollVelocity, expected);
        const metrics = normalizePipelineResult({}, {rawText: beatmap}).analysis.metrics;
        assert.equal(metrics["pattern.scroll.level"].value, level);
        assert.equal(metrics["pattern.scroll.changes"].value, expected.changes);
        assert.equal(metrics["pattern.scroll.spread"].value, expected.spread);
    }
});

test("short decorative spikes and one jump across many notes stay Light SV", () => {
    const times = Array.from({length: 120}, (_, i) => 1000 + i * 50);
    const flickers = times.slice(1, -1).flatMap(t => [svPoint(t, 10), svPoint(t + 1, 1)]);
    assert.equal(analyzeScrollVelocity(svChart(flickers, times)).level, "light");
    const chordTimes = times.flatMap(t => Array(4).fill(t));
    assert.equal(analyzeScrollVelocity(svChart([svPoint(2000, 10)], chordTimes)).level, "light");
});

test("SV uses real-time passage density and includes hold releases", () => {
    const starts = [3000, 6000, 9000, 12000];
    const pulses = starts.flatMap(t => [svPoint(t, 8), svPoint(t + 100, 1)]);
    const beatmap = svChart(pulses, [1000]) + "\n" +
        starts.map(t => `64,192,${t - 1000},128,0,${t + 100}:0:0:0:0:`).join("\n");
    assert.equal(analyzeScrollVelocity(beatmap, 1).level, "light");
    assert.equal(analyzeScrollVelocity(beatmap, 1.5).level, "hard");
});

test("map skill chip distinguishes the player's limit from the strongest chart skill", async () => {
    const {renderPractice} = await import("../../assets/overlay/runtime/practice-chip.js");
    const tier = {dataset: {}}, skill = {};
    const state = {skills: [{id:"skills.overall",label:"Overall",value:25},{id:"skills.stream",label:"Stream",value:20}]};
    renderPractice(tier, state, skill);
    assert.equal(skill.textContent, "Stream");
    assert.match(skill.title, /Chart peak.*displayed estimate/);
    renderPractice(tier, {...state,difficulty:{practice:{tier:"passable",skill:"Stamina"}}}, skill);
    assert.equal(skill.textContent, "Stamina");
    assert.match(skill.title, /Your limit · Stamina/);
    renderPractice(tier, {...state,analysisPending:true}, skill);
    assert.equal(skill.hidden, true);
});

test("a confirmed pass stands beside the same Practice peak and limit in both languages", async () => {
    const {renderPractice} = await import("../../assets/overlay/runtime/practice-chip.js");
    const chip = {dataset:{}}, skill = {};
    const state = {difficulty:{
        keys:4,
        practice:{tier:"dont-even-try", margin:-2.7165, skill:"Jumpstream"},
        personalPractice:{achievement:"passed", goal:"clear", peakSkill:"Stamina", peakSource:"minacalc-527", variantAttempts:1,
            bestDisplayAccuracy:.9461, bestMsd:23.45, pointsToClear:1.39}
    }, skills:[{id:"skills.technical", label:"Technical", value:30}]};
    renderPractice(chip, state, skill);
    assert.equal(chip.textContent, "Passed · Stretch");
    assert.equal(chip.dataset.achievement, "passed");
    assert.equal(chip.dataset.tier, "dont-even-try");
    assert.match(chip.title, /Best pass 94\.61%.*Best passed MSD 23\.45.*1\.39 percentage points/);
    assert.match(skill.title, /Your limit · Jumpstream.*Chart peak · Stamina/);
    renderPractice(chip, {...state, language:"ru"}, skill);
    assert.equal(chip.textContent, "Пройдено · Сложный вызов");
    assert.match(skill.title, /Ваш лимит · Jumpstream.*Пик карты · Stamina/);
    renderPractice(chip, {difficulty:{personalPractice:{achievement:"cleared"}}}, skill);
    assert.equal(chip.textContent, "Cleared");
    assert.equal(skill.hidden, true);
    renderPractice(chip, {...state, analysisPending:true}, skill);
    assert.equal(chip.hidden, true);
    assert.equal(chip.dataset.achievement, "");
});

test("widgets display SV independently of personal skill and clear it when the chart changes", async () => {
    const {renderPractice} = await import("../../assets/overlay/runtime/practice-chip.js");
    const tier = {dataset: {}}, group = {}, skill = {parentElement: group}, sv = {dataset: {}};
    const state = {language: "ru", difficulty: {scrollVelocity: {level: "memory-like", changes: 14, spread: 3.5}}};
    renderPractice(tier, state, skill, sv);
    assert.equal(sv.textContent, "SV на память");
    assert.match(sv.title, /14/);
    assert.match(sv.title, /3,5×/);
    assert.equal(tier.hidden, true);
    assert.equal(group.hidden, false);
    for (const [level, label] of [["light", "Light SV"], ["hard", "Hard SV"]]) {
        renderPractice(tier, {difficulty: {scrollVelocity: {level}, practice: {tier: "passable"}}}, skill, sv);
        assert.equal(sv.hidden, false);
        assert.equal(sv.dataset.level, level);
        assert.equal(sv.textContent, label);
        assert.equal(tier.textContent, "Challenging");
    }
    const noSv = {level: "none", changes: 0, spread: 1};
    renderPractice(tier, {difficulty: {scrollVelocity: noSv, practice: {tier: "clearable"}}}, skill, sv);
    assert.equal(sv.hidden, true);
    assert.equal(sv.textContent, "");
    assert.equal(sv.title, "");
    assert.equal(sv.dataset.level, "");
    assert.equal(tier.textContent, "Comfortable");
    assert.equal(group.hidden, false);
    renderPractice(tier, {difficulty: {scrollVelocity: noSv}}, skill, sv);
    assert.equal(group.hidden, true);
    renderPractice(tier, state, skill, sv);
    assert.equal(sv.hidden, false);
    renderPractice(tier, {...state, extensions: {analysisPending: true}}, skill, sv);
    assert.equal(group.hidden, true);
    assert.equal(sv.title, "");
    renderPractice(tier, {difficulty: {}}, skill, sv);
    assert.equal(sv.hidden, true);
});

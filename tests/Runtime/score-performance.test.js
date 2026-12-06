"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");

const scorePerformance = import("../../assets/analyzer-engines/mania-map-analyser/score-performance.mjs");

test("4K score goals match Mania Tracker's published Wife3 calibration", async () => {
  const { scoreGoalForPlay } = await scorePerformance;
  const cases = [
    { counts: [982, 15, 2, 0, 0, 1], accuracy: 0.997, od: 8, rate: 1, holdRatio: 0, client: "stable", expected: 0.9949 },
    { counts: [760, 216, 10, 8, 4, 2], accuracy: 0.973, od: 9, rate: 1.25, holdRatio: 0.42, client: "lazer", expected: 0.9717 },
    { counts: [940, 45, 10, 4, 0, 1], accuracy: 0.96, od: 5.5, rate: 0.75, holdRatio: 0.75, client: "stable", mods: ["EZ"], expected: 0.9755 },
    { counts: [980, 18, 1, 1, 0, 0], accuracy: 0.988, od: 8, rate: 1.5, holdRatio: 0.1, client: "lazer", mods: ["CL"], expected: 0.9974 },
    { counts: null, accuracy: 0.985, od: 8, rate: 1, holdRatio: 0.01, client: "stable", expected: 0.965 },
    { counts: [951, 37, 6, 2, 2, 2], accuracy: 0.98, od: 9, rate: 1, holdRatio: 0.2, client: "stable", mods: ["SV2"], expected: 0.9826 },
  ];

  for (const { expected, ...play } of cases) {
    assert.equal(scoreGoalForPlay({ ...play, keyCount: 4 }), expected);
  }
});

test("7K uses ScoreV2 judgement weights with the lazer LN adjustment", async () => {
  const { scoreGoalForPlay } = await scorePerformance;
  const play = { accuracy: 0.99, counts: [90, 3, 5, 0, 0, 2], keyCount: 7, holdRatio: 0.7, rate: 1.2 };
  const scoreV2 = (90 * 305 + 3 * 300 + 5 * 200) / 30500;
  assert.equal(scoreGoalForPlay({ ...play, client: "stable" }), Math.round(scoreV2 * 10000) / 10000);
  assert.equal(scoreGoalForPlay({ ...play, client: "lazer" }),
    Math.round((1 - (1 - scoreV2) * (1 + 0.41 * (0.7 - 0.06))) * 10000) / 10000);
  assert.equal(scoreGoalForPlay({ ...play, counts: [1, 1, 1, 1, 1, 95] }), null);
});

test("MinaCalc rates the selected goal at the actual speed and extrapolates above its solver cap", async () => {
  const { ratePlay } = await scorePerformance;
  const calls = [];
  const calculate = (raw, options) => {
    calls.push([raw, options]);
    return { values: { Overall: options.scoreGoal === 0.93 ? 20 : 22 } };
  };

  assert.equal(await ratePlay(calculate, "map", { musicRate: 1.25 }, null), null);
  const rating = await ratePlay(calculate, "map", { musicRate: 1.25 }, 0.99);
  assert.ok(rating > 22);
  assert.deepEqual(calls, [
    ["map", { musicRate: 1.25, scoreGoal: 0.965 }],
    ["map", { musicRate: 1.25, scoreGoal: 0.93 }],
  ]);
});

import { createHash } from "node:crypto";
import { readFile, readdir } from "node:fs/promises";
import { join } from "node:path";
import { OsuFileParser } from "../../assets/analyzer-engines/mania-map-analyser/vendor/js/parser/osuFileParser.js";
import { analyzeEtternaFromText } from "../../assets/analyzer-engines/mania-map-analyser/vendor/js/ett/calc.js";
import {
    normalizedWifeFromReplay,
    ratePlay,
    scoreGoalFromReplay,
} from "../../assets/analyzer-engines/mania-map-analyser/score-performance.mjs";
import { notesFor, osuText } from "./msd-fixtures.mjs";

const cap = 0.965;
const axes = ["Overall", "Stream", "Chordjack"];
const args = process.argv.slice(2);
const fromArchive = args[0] === "--archive";
const usage = "Usage: node tests/Parity/overall-minacalc.mjs [beatmap.osu rate normalized-Wife-0-to-1 | --archive plays-directory lazer-files-directory [sample-count]]";

let plays;
if (fromArchive) {
    const [, directory, files, countText = "24", ...extra] = args;
    const count = Number(countText);
    if (!directory || !files || extra.length || !Number.isInteger(count) || count < 1 || count > 100) {
        throw new Error(usage);
    }
    plays = await archiveSample(directory, files, count);
} else if (args.length) {
    const [file, rateText, wifeText, ...extra] = args;
    const rate = Number(rateText);
    const wife = Number(wifeText);
    if (extra.length || !Number.isFinite(rate) || rate <= 0 || !Number.isFinite(wife) || wife <= 0.8 || wife > 1) {
        throw new Error(usage);
    }

    const beatmap = await readFile(file, "utf8");
    if (!isNative4K(beatmap)) {
        throw new Error("The local comparison requires the original 4K mania chart.");
    }

    plays = [{ label: "Local 4K attempt", beatmap, rate, wife }];
} else {
    plays = ["stream", "chords"].map(pattern => {
        const notes = notesFor(pattern);
        const wife = normalizedWifeFromReplay(notes.map((_, index) => index % 8 === 0 ? 22 : 8));
        return { label: `Synthetic ${pattern}`, beatmap: osuText(notes), rate: 1, wife };
    });
}

const aggregate = [];
for (const { label, beatmap, rate, wife } of plays) {
    // Both engines see exactly the same chart bytes, rate, and score goal.
    // The replay adapter rounds the goal and limits its extrapolation to 99.75%.
    const goal = scoreGoalFromReplay([], wife);
    if (goal === null) throw new Error("Normalized Wife is below the solver's rating range.");
    const capped = Math.min(cap, goal);
    const analysis = [];
    for (const etternaVersion of ["0.72.3", "0.75.0"]) {
        const options = { musicRate: rate, etternaVersion };
        const solved = new Map();
        const solve = scoreGoal => {
            if (!solved.has(scoreGoal)) {
                solved.set(scoreGoal, analyzeEtternaFromText(beatmap, { ...options, scoreGoal }));
            }
            return solved.get(scoreGoal);
        };
        const native = await solve(capped);
        const highNative = await solve(goal);
        if (native.junkFile || highNative.junkFile || !(native.values.Overall > 0)
            || axes.some(axis => !Number.isFinite(native.values[axis]) || !Number.isFinite(highNative.values[axis]))) {
            throw new Error(`No comparable ratings for ${label}.`);
        }

        // The pinned Tracker applies the same 93%/96.5% growth rule to
        // every axis. Adapt the existing Overall-only solver to reuse the
        // calculation on these axes without running WASM again per skill.
        const extrapolated = {};
        for (const axis of axes) {
            extrapolated[axis] = native.values[axis] > 0
                ? await ratePlay(async (_, { scoreGoal }) => {
                    const result = await solve(scoreGoal);
                    return { values: { Overall: result.values[axis] }, junkFile: result.junkFile };
                }, beatmap, options, goal)
                : native.values[axis];
        }
        analysis.push({ etternaVersion, native: native.values, highNative: highNative.values, extrapolated });
    }

    const versionDelta = axis => analysis[1].native[axis] - analysis[0].native[axis];
    if (fromArchive) {
        aggregate.push({ version: axes.map(versionDelta),
            extrapolation: axes.map(axis => analysis[1].extrapolated[axis] - analysis[1].native[axis]) });
        continue;
    }

    console.log(`${label}. Rate ${rate.toFixed(4)}. Normalized Wife ${(100 * wife).toFixed(4)}%. Solvers compared at ${(100 * capped).toFixed(2)}% and ${(100 * goal).toFixed(2)}%.`);
    console.table(analysis.map(item => ({
        version: item.etternaVersion,
        ...Object.fromEntries(axes.map(axis => [axis, item.native[axis].toFixed(4)])),
        ...Object.fromEntries(axes.map(axis => [`${axis} extrapolation Δ`, (item.extrapolated[axis] - item.native[axis]).toFixed(4)])),
    })));
    console.log("0.75.0 minus 0.72.3 at the same capped goal:",
        axes.map(axis => `${axis} ${versionDelta(axis).toFixed(4)}`).join(", "));
    for (const result of analysis) {
        console.log(`Raw solver above-cap change with ${result.etternaVersion}:`,
            axes.map(axis => `${axis} ${(result.highNative[axis] - result.native[axis]).toFixed(4)}`).join(", "));
    }
}

if (fromArchive) {
    console.log(`Matched ${aggregate.length} local passes on distinct SHA-256-verified 4K chart revisions. Normalized Wife > 96.5%.`);
    console.table(axes.flatMap((axis, index) => [
        summary(axis, "0.75.0 − 0.72.3 at 96.5%", aggregate.map(item => item.version[index])),
        summary(axis, "0.75.0 extrapolation above 96.5%", aggregate.map(item => item.extrapolation[index])),
    ]));
}
console.log("The public play path extrapolates Overall only. The profile stores capped seven-skill SSRs.");
console.log("These are sensitivity comparisons on matched inputs. Mania Tracker's server pool and independent LN model are unavailable.");

function summary(axis, comparison, values) {
    return { axis, comparison, mean: (values.reduce((sum, value) => sum + value, 0) / values.length).toFixed(4),
        min: Math.min(...values).toFixed(4), max: Math.max(...values).toFixed(4) };
}

function isNative4K(beatmap) {
    const chart = new OsuFileParser(beatmap);
    chart.process();
    return chart.columnCount === 4 && chart.gameMode === "3";
}

async function archiveSample(directory, files, count) {
    const attempts = [];
    for (const name of await readdir(directory)) {
        if (!name.endsWith(".json")) continue;
        let play;
        try {
            play = JSON.parse((await readFile(join(directory, name), "utf8")).replace(/^\uFEFF/, ""));
        } catch (error) {
            if (error instanceof SyntaxError || error.code === "ENOENT") continue;
            throw error;
        }
        const replay = play?.replay;
        const wife = play?.profile?.wife;
        const rate = play?.rate;
        const time = Date.parse(play?.capturedAt);
        if (play?.keys !== 4 || play.passed !== true || play.isVibro === true || replay?.source !== "lazer"
            || typeof replay.chartHash !== "string" || !/^[a-f\d]{64}$/i.test(replay.chartHash)
            || typeof replay.mods !== "string" || replay.mods.split(",").some(mod => !["", "NM", "HT", "DC", "DT", "NC"].includes(mod.trim()))
            || !Number.isFinite(wife) || wife <= cap || wife > 1 || !Number.isFinite(rate) || rate <= 0 || !Number.isFinite(time)) {
            continue;
        }
        attempts.push({ hash: replay.chartHash.toLowerCase(), rate, wife, time });
    }
    attempts.sort((a, b) => b.time - a.time || a.hash.localeCompare(b.hash) || a.rate - b.rate);

    const seen = new Set();
    const sample = [];
    for (const { hash, rate, wife } of attempts) {
        if (seen.has(hash)) continue;
        seen.add(hash);
        let contents;
        try {
            contents = await readFile(join(files, hash[0], hash.slice(0, 2), hash));
        } catch (error) {
            if (error.code === "ENOENT") continue;
            throw error;
        }
        if (createHash("sha256").update(contents).digest("hex") !== hash) continue;
        const beatmap = contents.toString("utf8");
        if (!isNative4K(beatmap)) continue;
        sample.push({ label: "Matched local attempt", beatmap, rate, wife });
        if (sample.length === count) break;
    }
    if (sample.length === 0) {
        throw new Error("No matching local 4K passes above 96.5% Wife with verified chart files.");
    }
    return sample;
}

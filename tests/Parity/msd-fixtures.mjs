// Original repeatable 4K rice charts, 256 notes each. Times are in map milliseconds.
export function notesFor(pattern) {
    const pairs = [[0, 2], [0, 3], [1, 3], [1, 2]];
    return Array.from({ length: 256 }, (_, i) => {
        if (pattern === "stream") return { time: 1000 + i * 105, column: i % 4 };
        const row = Math.floor(i / 2);
        return { time: 1000 + row * 130, column: pairs[row % pairs.length][i % 2] };
    });
}

export function osuText(notes) {
    return [
        "osu file format v14", "", "[General]", "Mode: 3", "", "[Metadata]", "Artist: Fixture", "Title: MinaCalc parity",
        "Creator: Test", "Version: 4K", "", "[Difficulty]", "CircleSize:4", "OverallDifficulty:8", "",
        "[TimingPoints]", "0,500,4,2,1,100,1,0", "", "[HitObjects]",
        ...notes.map(({ time, column }) => `${64 + column * 128},192,${time},1,0,0:0:0:0:`),
    ].join("\n");
}

// Reference 4K MinaCalc 0.72.3 WASM and Wife3 calibration from aleju03/mania-tracker
// at a7d9df9a759e21d75599b4f7c6a7b4ee9d9ab0b5. The reference used the row masks and
// times directly (no overlay parser). See algorithms/player/skill-ratings.ts and
// algorithms/dan-calc/crates/leoblack-ett/minacalc/minaclac-72.3.wasm at that revision.
export const cases = [
    { pattern: "stream", rate: 1, chartMsd: 6.12534, playMsd: 5.22796, usedReplay: false, counts: [190, 45, 12, 5, 3, 1] },
    { pattern: "chords", rate: 1.25, chartMsd: 23.89491, playMsd: 23.53981, usedReplay: false, counts: [190, 45, 12, 5, 3, 1] },
    { pattern: "stream", rate: 0.95, chartMsd: 5.31492, playMsd: 6.88668, usedReplay: true, counts: [200, 56, 0, 0, 0, 0],
        offsets: [...Array(200).fill(12), ...Array(56).fill(39)] },
    { pattern: "chords", rate: 1, chartMsd: 19.88103, playMsd: 19.82880, usedReplay: false, counts: [212, 0, 44, 0, 0, 0],
        offsets: [...Array(212).fill(16), ...Array(44).fill(73)] },
];

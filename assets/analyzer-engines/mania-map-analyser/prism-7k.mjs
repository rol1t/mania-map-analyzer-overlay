// The ABI and the pinned calculator source are documented in tools/prism-wasm.
const axes = ["overall", "chordstream", "bracket", "jack", "technical", "delay", "ln"];
const supportedMods = new Set(["NM", "DT", "NC", "HT", "DC", "HD", "FL", "FI", "MR", "NF", "SD", "PF"]);
let modulePromise;

async function loadModule() {
    const response = await fetch(new URL("./prism-7k.wasm", import.meta.url));
    if (!response.ok) throw new Error("Prism module HTTP " + response.status);
    const { instance } = await WebAssembly.instantiate(await response.arrayBuffer());
    return instance.exports;
}

export async function rateSevenKeyChart(text, rate, options = {}, mods = []) {
    const od = options.odFlag == null || options.odFlag === "" ? NaN : Number(options.odFlag);
    if ((options.keyOverride != null && Number(options.keyOverride) !== 7) || options.cvtFlag
        || (options.odFlag != null && options.odFlag !== "" && !Number.isFinite(od))
        || mods.some(mod => !supportedMods.has(mod) && !(mod === "DA" && Number.isFinite(od)))) {
        throw new Error("Prism cannot rate this 7K chart with the selected modifiers.");
    }
    modulePromise ??= loadModule().catch(error => { modulePromise = undefined; throw error; });
    const wasm = await modulePromise;
    const bytes = new TextEncoder().encode(text);
    const input = wasm.chart_buffer(bytes.length);
    new Uint8Array(wasm.memory.buffer, input, bytes.length).set(bytes);
    const output = wasm.rate_chart(rate, od);
    if (!output) return null;
    const scores = new Float64Array(wasm.memory.buffer, output, axes.length);
    const values = {};
    for (const [index, axis] of axes.entries()) {
        if (Number.isFinite(scores[index])) values[axis] = scores[index];
    }
    return values;
}

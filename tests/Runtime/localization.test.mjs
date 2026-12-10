import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const root = new URL("../../assets/localization/", import.meta.url);
const read = async file => JSON.parse((await readFile(new URL(file, root), "utf8")).replace(/^\uFEFF/, ""));
const english = await read("en.json");
const { languages } = await read("manifest.json");
const argumentsOf = text => [...text.matchAll(/\{(\d+)(?:[,}:])/g)].map(match => match[1]).sort();

for (const language of languages) {
    test(`launcher captions and format arguments are complete in ${language.id}`, async () => {
        const strings = await read(language.file);
        assert.deepEqual(Object.keys(strings).sort(), Object.keys(english).sort());
        for (const [key, value] of Object.entries(strings)) {
            assert.ok(typeof value === "string" && value.trim(), key);
            assert.deepEqual(argumentsOf(value), argumentsOf(english[key]), key);
        }
    });
}

import assert from "node:assert/strict";
import test from "node:test";

test("the calculator terminates canceled work and ignores the retired worker's messages", async () => {
    const installed = new Map();
    const install = (name, value) => {
        installed.set(name, Object.getOwnPropertyDescriptor(globalThis, name));
        Object.defineProperty(globalThis, name, { value, writable: true, configurable: true });
    };
    const requests = [];
    const workers = [];
    const updates = [];
    const replies = [];
    let unload;

    install("location", { hash: "#local-session" });
    install("addEventListener", (type, handler) => {
        if (type === "pagehide") unload = handler;
    });
    install("fetch", (path, options) => {
        assert.equal(options.headers["X-Calculator-Session"], "local-session");
        requests.push({ path, options });
        if (options.method === "POST") {
            replies.push({ path, body: JSON.parse(options.body) });
            return Promise.resolve({ ok: true });
        }
        return new Promise((resolve, reject) => {
            updates.push(state => resolve({ ok: true, json: async () => state }));
            options.signal.addEventListener("abort", () => reject(options.signal.reason), { once: true });
        });
    });
    install("Worker", class {
        constructor() {
            workers.push(this);
        }
        postMessage(message) {
            this.job = message;
        }
        terminate() {
            this.terminated = true;
        }
    });

    try {
        await import("../../assets/analyzer-engines/mania-map-analyser/calculator-page.mjs");
        assert.equal(requests[0].path, "/calculator/job?after=0");
        updates.shift()({ revision: 1, job: { mode: "play", input: { beatmap: "first" } } });
        await new Promise(resolve => setImmediate(resolve));
        const first = workers[0];
        assert.equal(first.job.revision, 1);

        // The server may skip the idle revision if a replacement is already queued.
        updates.shift()({ revision: 3, job: { mode: "play", input: { beatmap: "second" } } });
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(first.terminated, true);
        assert.equal(workers[1].job.revision, 3);

        first.onmessage({ data: { revision: 1, result: { msd: 4 } } });
        workers[1].onmessage({ data: { revision: 3, result: { msd: 7 } } });
        assert.deepEqual(replies, [{ path: "/calculator/job/3", body: { result: { msd: 7 } } }]);
        updates.shift()({ revision: 4, job: null });
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(workers[1].terminated, undefined);
    } finally {
        unload?.();
        for (const [name, descriptor] of installed) {
            if (descriptor) Object.defineProperty(globalThis, name, descriptor);
            else delete globalThis[name];
        }
    }
    assert.equal(workers[1].terminated, true);
});

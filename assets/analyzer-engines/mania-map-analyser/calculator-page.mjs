const session = location.hash.slice(1);
const headers = { "X-Calculator-Session": session };
const lifetime = new AbortController();
let worker;
let active;

function terminateWorker() {
    worker?.terminate();
    worker = undefined;
    active = undefined;
}

async function complete({ revision, result, error }) {
    if (revision !== active) return;
    active = undefined;
    if (error) terminateWorker();
    const response = await fetch(`/calculator/job/${revision}`, {
        method: "POST",
        headers: { ...headers, "Content-Type": "application/json" },
        body: JSON.stringify({ result, error }),
        signal: lifetime.signal
    });
    if (!response.ok && response.status !== 409) {
        throw new Error("Could not return the local calculator result.");
    }
}

function fail() {
    lifetime.abort();
    terminateWorker();
}

function createWorker() {
    const current = new Worker(new URL("./calculator-worker.mjs", import.meta.url), { type: "module" });
    current.onmessage = ({ data }) => {
        if (worker === current) complete(data).catch(fail);
    };
    current.onerror = event => {
        event.preventDefault();
        if (worker === current && active !== undefined) {
            complete({ revision: active, error: "unavailable" }).catch(fail);
        }
    };
    return current;
}

globalThis.addEventListener("pagehide", fail, { once: true });

async function run() {
    if (!session) return;
    let after = 0;
    while (!lifetime.signal.aborted) {
        const response = await fetch(`/calculator/job?after=${after}`, { headers, signal: lifetime.signal });
        if (response.status === 204) continue;
        if (!response.ok) break;
        const { revision, job } = await response.json();
        after = revision;
        if (active !== undefined && active !== revision) terminateWorker();
        if (!job) continue;
        active = revision;
        try {
            worker ??= createWorker();
            worker.postMessage({ revision, job });
        } catch {
            await complete({ revision, error: "unavailable" });
        }
    }
    fail();
}

run().catch(fail);

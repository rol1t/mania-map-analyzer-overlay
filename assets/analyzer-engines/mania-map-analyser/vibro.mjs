export function hasJackProfile(values) {
    return values?.Overall > 0 && (values.JackSpeed >= 0.95 * values.Overall || values.Chordjack >= 0.9 * values.Overall);
}

// At extreme speeds MinaCalc can rate a sustained repeating chord as Chordjack rather than JackSpeed.
// A short burst or changing chord shapes don't establish that this is a vibro chart.
function dominatedByFastRepeats(taps, rate) {
    let repeated = 0, rows = 0, run = 0, start = 0, last = 0, previous = 0;
    for (let i = 0; i < taps.length;) {
        const time = taps[i].t;
        let mask = 0;
        while (i < taps.length && taps[i].t === time) mask |= 1 << taps[i++].k;
        if (mask !== previous || time - last > 55 * rate) {
            if (last - start >= 1000 * rate) repeated += run;
            start = time;
            run = 0;
        }
        previous = mask;
        last = time;
        run++;
        rows++;
    }
    if (last - start >= 1000 * rate) repeated += run;
    return rows > 0 && repeated >= rows / 2;
}

export function detectVibro(raw, rate, metadata, eligible, values, keys) {
    const named = /vibro/i.test([metadata?.Title ?? metadata?.title, metadata?.Version ?? metadata?.version].join(" "));
    if (!named && !(eligible && hasJackProfile(values))) return null;
    const info = { targetKps: null, laneKps: null };
    const recognized = named || values.JackSpeed >= 0.95 * values.Overall;
    if (!raw || !(rate > 0) || !Number.isInteger(keys) || keys < 1 || keys > 18) return recognized ? info : null;
    // Peak complete one-second window containing sustained repeated presses on a single lane.
    // Simultaneous heads count separately; releases and duplicate heads on the same lane do not.
    const section = raw.split(/^\[HitObjects\][ \t]*\r?$/mi)[1]?.split(/^\[/m, 1)[0];
    if (!section) return recognized ? info : null;
    const heads = [];
    for (const line of section.split(/\r?\n/)) {
        const [x,,time,type] = line.split(",", 4).map(Number);
        if (!Number.isFinite(x) || !Number.isFinite(time) || !(type & 129)) continue;
        heads.push({ t: time, k: Math.max(0, Math.min(keys - 1, Math.floor(x * keys / 512))) });
    }
    heads.sort((a,b) => a.t - b.t || a.k - b.k);
    const taps = heads.filter((h,i) => !i || h.t !== heads[i-1].t || h.k !== heads[i-1].k);
    if (!recognized && !dominatedByFastRepeats(taps, rate)) return null;
    const lanes = Array.from({ length: keys }, () => ({ times: [], first: 0 }));
    let start = 0;
    for (let i = 0; i < taps.length;) {
        const t = taps[i].t;
        while (i < taps.length && taps[i].t === t) {
            const lane = lanes[taps[i++].k];
            if (t - lane.times.at(-1) > 175 * rate) lane.first = lane.times.length;
            lane.times.push(t);
        }
        while (taps[start].t <= t - 1000 * rate) start++;
        let fastest = 0;
        for (const lane of lanes) {
            while (lane.first < lane.times.length && lane.times[lane.first] <= t - 1000 * rate) lane.first++;
            if (t - lane.times.at(-1) <= 175 * rate && lane.times.at(-1) - lane.times[lane.first] >= 700 * rate)
                fastest = Math.max(fastest, lane.times.length - lane.first);
        }
        if (fastest >= 7 && (fastest > (info.laneKps ?? 0) || fastest === info.laneKps && i - start > info.targetKps)) {
            info.laneKps = fastest;
            info.targetKps = i - start;
        }
    }
    return info;
}

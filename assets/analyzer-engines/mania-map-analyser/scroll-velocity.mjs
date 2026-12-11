// Measure the shape of an approach in map time. Rate changes how quickly the
// player encounters successive shapes while preserving the chart's SV pattern.
const sliceMapMs = 100;
const slices = 4;
const passageRealMs = 8000;

export function analyzeScrollVelocity(raw, rate = 1) {
    if (typeof raw !== "string" || !Number.isFinite(rate) || rate <= 0) return null;
    let section = "";
    const points = [];
    const rows = new Set();
    for (const line of raw.split(/\r?\n/)) {
        if (line.startsWith("[")) { section = line.trim(); continue; }
        if (section !== "[TimingPoints]" && section !== "[HitObjects]") continue;
        if (!line.includes(",") || line.startsWith("//")) continue;
        const fields = line.split(",");
        if (section === "[HitObjects]") {
            const time = Number(fields[2]), type = Number(fields[3]);
            if (!Number.isFinite(time) || !(type & 129)) continue;
            rows.add(time);
            if (type & 128) {
                const tail = Number(fields[5]?.split(":")[0]);
                if (Number.isFinite(tail) && tail > time) rows.add(tail);
            }
        } else {
            const time = Number(fields[0]), length = Number(fields[1]);
            const red = fields[6] === undefined || Number(fields[6]) === 1;
            if (Number.isFinite(time) && Number.isFinite(length) && (red ? length > 0 : length < 0))
                points.push({time, length, red});
        }
    }
    if (!points.length || !rows.size) return null;
    const times = [...rows].sort((a, b) => a - b);
    const segments = scrollSegments(points, times[0], times.at(-1));
    let low = segments[0].speed, high = low;
    for (const {speed} of segments) {
        low = Math.min(low, speed);
        high = Math.max(high, speed);
    }
    // Gimmick stops can use BPMs whose speed ratio overflows a double. JSON has no
    // Infinity, so report the largest finite spread instead of a missing value.
    const spread = Math.round(high / low * 100) / 100;
    return {
        level: segments.length === 1 ? "none" : readingLevel(segments, times, rate),
        changes: segments.length - 1,
        spread: Number.isFinite(spread) ? spread : Number.MAX_VALUE,
    };
}

// Effective legacy mania speed is proportional to BPM times the inherited multiplier.
// Apply all control points at one timestamp before measuring the change.
function scrollSegments(points, start, end) {
    points.sort((a, b) => a.time - b.time || Number(b.red) - Number(a.red));
    let beat = points.find(p => p.red)?.length ?? 500;
    let multiplier = 1;
    const segments = [{time: start, speed: 1 / beat, distance: 0}];
    for (let i = 0; i < points.length;) {
        const at = points[i].time;
        if (at > end) break;
        while (i < points.length && points[i].time === at) {
            const p = points[i++];
            if (p.red) { beat = p.length; multiplier = 1; }
            else multiplier = Math.min(10, Math.max(0.1, -100 / p.length));
        }
        const speed = multiplier / beat;
        const previous = segments.at(-1);
        if (at <= start) {
            previous.speed = speed;
        } else if (Math.max(speed / previous.speed, previous.speed / speed) >= 1.01) {
            const distance = previous.distance + (at - previous.time) * previous.speed;
            segments.push({time: at, speed, distance});
        }
    }
    return segments;
}

function readingLevel(segments, rows, rate) {
    // Each sample follows the same boundary of successive notes' approaches.
    // Its cursor only moves forward, even on maps with thousands of control points.
    const cursors = Array(slices + 1).fill(0);
    const positions = Array(slices + 1);
    const moderate = [];
    const severe = [];
    const approachMs = slices * sliceMapMs;
    const passageMs = passageRealMs * rate;
    let level = "light";
    for (const time of rows) {
        let shortest = Infinity, longest = 0;
        for (let i = 0; i <= slices; i++) {
            const at = time - (slices - i) * sliceMapMs;
            let j = cursors[i];
            while (j + 1 < segments.length && segments[j + 1].time <= at) j++;
            cursors[i] = j;
            const segment = segments[j];
            positions[i] = segment.distance + (at - segment.time) * segment.speed;
            if (i > 0) {
                const travel = positions[i] - positions[i - 1];
                shortest = Math.min(shortest, travel);
                longest = Math.max(longest, travel);
            }
        }

        // Equal-duration slices measure visible travel. A brief spike followed by a
        // recovery can have a large instantaneous ratio but move notes very little.
        const contrast = longest / shortest;
        if (contrast < 2) continue;
        if (!moderate.length || time - moderate.at(-1) >= approachMs) {
            moderate.push(time);
            if (moderate.length > 4) moderate.shift();
            if (moderate.length === 4 && time - moderate[0] <= passageMs) level = "hard";
        }

        if (contrast < 4 || (severe.length && time - severe.at(-1).time < approachMs)) continue;
        while (severe.length && time - severe[0].time > passageMs) severe.shift();
        const distance = positions[slices] - positions[0];
        const profile = positions.slice(1, slices).map(p => (p - positions[0]) / distance);
        // Treat a recurring acceleration/brake shape as familiar, including a pair
        // of alternating shapes. Compare the fraction of travel at each boundary.
        const familiar = severe.slice(-2).some(read =>
            profile.every((fraction, i) => Math.abs(fraction - read.profile[i]) < 0.15));
        if (!familiar) {
            severe.push({time, profile});
            if (severe.length === 6) return "memory-like";
        }
    }
    return level;
}

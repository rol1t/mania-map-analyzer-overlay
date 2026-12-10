const tiers = {
    clearable: ["Clearable", "По силам"],
    passable: ["Passable", "На грани"],
    "dont-even-try": ["Don't even try", "Пока слишком сложно"]
};

const scrollLevels = {
    light: ["Light SV", "Лёгкая SV", "Mild speed changes.", "Скорость прокрутки меняется незначительно."],
    hard: ["Hard SV", "Сложная SV", "Speed changes make notes harder to read.", "Сложные изменения скорости прокрутки затрудняют чтение нот."],
    "memory-like": ["Memory-like SV", "SV на память", "Some passages may need memorization.", "Скорость прокрутки меняется так, что отдельные отрывки, возможно, придётся запомнить."]
};

export function renderPractice(node, state, skillNode, svNode) {
    const ru = state.language === "ru";
    const difficulty = state.analysisPending || state.extensions?.analysisPending ? {} : state.difficulty ?? {};
    const vibro = difficulty.vibro;
    const estimate = difficulty.practice;
    let label = "", detail = "";
    if (vibro) {
        const kps = Number.isFinite(vibro.targetKps) ? (ru ? " · цель " : " · target ") + vibro.targetKps + " KPS" : "";
        label = (ru ? "Вибро · MSD неточен" : "Vibro · MSD unreliable") + kps;
        detail = ru ? "Скорость нажатий на самом плотном участке вибро" : "Target in the densest sustained vibro section";
        if (Number.isFinite(vibro.laneKps)) detail += " · " + vibro.laneKps + (ru ? " KPS на одну клавишу" : " KPS on one key");
    } else if (tiers[estimate?.tier]) {
        label = tiers[estimate.tier][ru ? 1 : 0];
        detail = {
            clearable: ru ? "Даже по самому сложному для вас навыку ваш рейтинг выше требований карты минимум на 1 MSD." : "Your limiting skill exceeds the chart demand by at least 1 MSD.",
            passable: ru ? "Карта близка к вашему уровню. По самому сложному для вас навыку запас меньше 1 MSD, а отставание — не больше 2 MSD." : "Your limiting skill margin is between −2 and below +1 MSD.",
            "dont-even-try": ru ? "По самому сложному для вас навыку карта выше вашего уровня более чем на 2 MSD." : "The chart exceeds your limiting skill by more than 2 MSD."
        }[estimate.tier];
    }
    const sv = difficulty.scrollVelocity;
    const level = Object.hasOwn(scrollLevels, sv?.level) ? scrollLevels[sv.level] : null;
    const svLabel = level?.[ru ? 1 : 0] ?? "";
    const svDetails = level ? [level[ru ? 3 : 2]] : [];
    if (level && Number.isFinite(sv.changes)) svDetails.push((ru ? "Смен скорости: " : "Speed changes: ") + sv.changes);
    if (level && Number.isFinite(sv.spread) && sv.spread > 0)
        svDetails.push((ru ? "Разброс скоростей: " : "Speed spread: ") + sv.spread.toLocaleString(ru ? "ru" : "en") + "×");
    const svHint = svDetails.join(" · ");
    if (svNode) {
        if (svNode.hidden !== !level) svNode.hidden = !level;
        if (svNode.textContent !== svLabel) svNode.textContent = svLabel;
        if (svNode.title !== svHint) svNode.title = svHint;
        const key = level ? sv.level : "";
        if (svNode.dataset.level !== key) svNode.dataset.level = key;
    } else if (level) {
        label = [label, svLabel].filter(Boolean).join(" · ");
        detail = [detail, svHint].filter(Boolean).join(" · ");
    }
    if (skillNode) {
        const pending = state.analysisPending || state.extensions?.analysisPending;
        const top = pending || vibro ? null : (state.skills ?? []).reduce((best, s) =>
            s?.label && !["overall", "skills.overall"].includes(s.id?.toLowerCase()) &&
            s.label.toLowerCase() !== "overall" && Number.isFinite(s.value) && s.value > (best?.value ?? 0) ? s : best, null);
        const personal = !pending && !vibro && estimate?.skill;
        const name = personal || top?.label || "";
        if (skillNode.textContent !== name) skillNode.textContent = name;
        if (skillNode.hidden !== !name) skillNode.hidden = !name;
        const hint = !name ? "" : personal
            ? (ru ? "Из основных навыков этой карты здесь у вас самый маленький запас." : "Limiting skill. This is your smallest skill margin on this chart.")
            : (ru ? "На этой скорости у карты самая высокая оценка по этому навыку." : "The highest rated chart skill at the current rate.");
        if (skillNode.title !== hint) skillNode.title = hint;
        const group = skillNode.parentElement;
        const empty = !name && !label && !(svNode && level);
        if (group && group.hidden !== empty) group.hidden = empty;
    }
    const tier = vibro ? "vibro" : estimate?.tier || "";
    if (node.hidden !== !label) node.hidden = !label;
    if (node.dataset.tier !== tier) node.dataset.tier = tier;
    if (node.textContent !== label) node.textContent = label;
    if (node.title !== detail) node.title = detail;
}

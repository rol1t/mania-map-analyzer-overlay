const tiers = {
    clearable: ["Comfortable", "Комфортно"],
    passable: ["Challenging", "Вызов"],
    "dont-even-try": ["Stretch", "Сложный вызов"],
    insufficient: ["Insufficient data", "Мало данных"]
};

const achievements = {
    passed: ["Passed", "Пройдено"],
    almost: ["Almost clear", "Почти клир"],
    cleared: ["Cleared", "Клир"]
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
    const personal = difficulty.personalPractice;
    const language = ru ? 1 : 0;
    const achievement = Object.hasOwn(achievements, personal?.achievement) ? personal.achievement : "";
    const workload = estimate?.tier || (difficulty.keys === 4 && personal?.peakSource && !vibro ? "insufficient" : "");
    let label = "", detail = "";
    if (vibro) {
        const kps = Number.isFinite(vibro.targetKps) ? (ru ? " · цель " : " · target ") + vibro.targetKps + " KPS" : "";
        label = (ru ? "Вибро · MSD неточен" : "Vibro · MSD unreliable") + kps;
        detail = ru ? "Скорость нажатий на самом плотном участке вибро" : "Target in the densest sustained vibro section";
        if (Number.isFinite(vibro.laneKps)) detail += " · " + vibro.laneKps + (ru ? " KPS на одну клавишу" : " KPS on one key");
    } else if (Object.hasOwn(tiers, workload)) {
        label = tiers[workload][language];
        detail = {
            clearable: ru ? "Даже по самому сложному для вас навыку ваш рейтинг выше требований карты минимум на 1 MSD." : "Your limiting skill exceeds the chart demand by at least 1 MSD.",
            passable: ru ? "Карта близка к вашему уровню. По самому сложному для вас навыку запас меньше 1 MSD, а отставание — не больше 2 MSD." : "Your limiting skill margin is between −2 and below +1 MSD.",
            "dont-even-try": ru ? "По самому сложному для вас навыку карта выше вашего уровня более чем на 2 MSD." : "The chart exceeds your limiting skill by more than 2 MSD.",
            insufficient: ru ? "Для сравнения недостаточно подходящих данных." : "The archive or analysis is too limited for a personal comparison."
        }[workload];
    }
    if (achievement) label = [achievements[achievement][language], label].filter(Boolean).join(" · ");
    const format = (value, digits = 2) => value.toLocaleString(ru ? "ru" : "en", { maximumFractionDigits: digits });
    if (Number.isFinite(estimate?.margin)) {
        detail = [detail, (ru ? "Запас " : "Skill margin ") + format(estimate.margin) + " MSD · " + estimate.skill].filter(Boolean).join(" · ");
    }
    if (personal) {
        const details = [detail, (ru ? "Попыток в этом варианте " : "Saved attempts on this variant ") + (personal.variantAttempts ?? 0)];
        if (Number.isFinite(personal.bestDisplayAccuracy)) {
            details.push((ru ? "Лучший проход " : "Best pass ") + format(100 * personal.bestDisplayAccuracy) + "%");
        }
        if (Number.isFinite(personal.bestMsd)) {
            details.push((ru ? "Лучший MSD прохода " : "Best passed MSD ") + format(personal.bestMsd));
        }
        if (personal.goal === "pass") {
            details.push(ru ? "Цель — первый проход" : "Aim for a first pass");
        } else if (personal.goal === "clear") {
            const gap = personal.pointsToClear;
            const goal = Number.isFinite(gap) ? (gap < .005 ? "<" + format(.01) : format(gap)) : null;
            details.push(goal === null
                ? ru ? "Цель — 96% stable" : "Aim for 96% stable"
                : goal + (ru ? " п. п. до клира на 96%" : " percentage points to 96% clear"));
        }
        if (Number.isFinite(personal.profileCharts) && personal.profileCharts > 0) {
            details.push((ru ? "Карт в профиле " : "Profile charts ") + personal.profileCharts);
        }
        const f = personal.forecast;
        if (Number.isFinite(f?.pass) && Number.isFinite(f?.clear) && Number.isFinite(f?.accuracyOnPass)) {
            details.push(ru
                ? `Следующая сохранённая попытка — проход ${format(100 * f.pass, 0)}% · клир ${format(100 * f.clear, 0)}% · ожидаемая stable-точность среди проходов с известной точностью ${format(100 * f.accuracyOnPass)}%`
                : `Next saved attempt — pass ${format(100 * f.pass, 0)}% · clear ${format(100 * f.clear, 0)}% · expected stable accuracy on passes with known accuracy ${format(100 * f.accuracyOnPass)}%`);
        }
        detail = details.filter(Boolean).join(" · ");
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
        const limit = !pending && !vibro && estimate?.skill;
        const peak = !pending && !vibro && (personal?.peakSkill || top?.label);
        const name = limit || peak || "";
        if (skillNode.textContent !== name) skillNode.textContent = name;
        if (skillNode.hidden !== !name) skillNode.hidden = !name;
        const source = personal?.peakSource === "minacalc-527"
            ? (ru ? "MinaCalc 527 для подбора" : "MinaCalc 527 practice")
            : (ru ? "по отображаемой оценке" : "displayed estimate");
        const hint = [
            limit && (ru ? "Ваш лимит · " : "Your limit · ") + limit,
            peak && (ru ? "Пик карты · " : "Chart peak · ") + peak + " · " + source
        ].filter(Boolean).join(" | ");
        if (skillNode.title !== hint) skillNode.title = hint;
        const group = skillNode.parentElement;
        const empty = !name && !label && !(svNode && level);
        if (group && group.hidden !== empty) group.hidden = empty;
    }
    const tier = vibro ? "vibro" : workload;
    if (node.hidden !== !label) node.hidden = !label;
    if (node.dataset.tier !== tier) node.dataset.tier = tier;
    if (node.dataset.achievement !== achievement) node.dataset.achievement = achievement;
    if (node.textContent !== label) node.textContent = label;
    if (node.title !== detail) node.title = detail;
}

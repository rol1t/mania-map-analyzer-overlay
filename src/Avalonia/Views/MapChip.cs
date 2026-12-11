using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal sealed record MapChip(string Label, string Fill, string HintKey, string? HintValue = null)
{
    public string Hint => HintValue is null ? UiText.Get(HintKey) : UiText.Format(HintKey, HintValue);

    internal static MapChip Mod(string label) => label switch
    {
        "NM" => new(label, "#444147", "chip.nm"),
        "HT" or "DC" => new(label, "#325D45", "chip." + label.ToLowerInvariant()),
        "DT" or "NC" => new(label, "#793B47", "chip." + label.ToLowerInvariant()),
        _ when label.EndsWith('×') => new(label, "#444147", "home.rate_hint"),
        _ => new(label, "#444147", "home.mod", label)
    };

    internal static MapChip Keys(int keys) => new($"{keys}K", "#494553", "home.keys_hint", keys.ToString());

    internal static IEnumerable<MapChip> ForReplay(Play play)
    {
        if (play.Replay is not { } stamp)
        {
            yield break;
        }
        var client = stamp.Source switch
        {
            "etterna" => "Etterna",
            "stable" => "osu!stable",
            "lazer" => "osu!lazer",
            _ => null
        };
        if (client is not null)
        {
            yield return new(client, "#494553", "chip.replay_client", client);
        }
        if (play.Keys is > 0)
        {
            yield return Keys(play.Keys.Value);
        }
        if (stamp.Source != "etterna" && (!stamp.ModsKnown || stamp.Mods is null))
        {
            yield return new(UiText.Get("practice.conditions_unknown"), "#494553", "practice.conditions_unknown_hint");
            yield break;
        }
        var label = PlaybackModifiers.Label(play.Rate, stamp.Source == "etterna" ? null : stamp.Mods);
        foreach (var token in label.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Mod(token);
        }
    }

    internal static IEnumerable<MapChip> SelectedMap(LocalGameFrame frame, MapPracticeSnapshot? practice = null, bool personalize = true,
        bool trustWorkload = true)
    {
        var difficulty = frame.View.Difficulty;
        if (difficulty.Keys is > 0)
        {
            yield return Keys(difficulty.Keys.Value);
        }
        if (frame.ConditionsKnown)
        {
            foreach (var mod in difficulty.ChartModLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                yield return Mod(mod);
            }
        }
        else
        {
            yield return new(UiText.Get("practice.conditions_unknown"), "#494553", "practice.conditions_unknown_hint");
        }
        practice ??= difficulty.PersonalPractice;
        var estimate = personalize && trustWorkload && frame.ConditionsKnown ? difficulty.Practice : null;
        foreach (var chip in Personal(estimate, personalize ? practice : null, difficulty.Keys == 4 && difficulty.Vibro is null))
        {
            yield return chip;
        }
        var peak = frame.View.Skills.Where(s => !IsOverall(s) && s.Value is > 0 && double.IsFinite(s.Value.Value))
            .MaxBy(s => s.Value);
        foreach (var chip in new ChartSkillChips(practice?.PeakSkill ?? peak?.Label, estimate?.Skill,
                     practice?.PeakSource != PracticePersonalization.PracticeSource).Visible)
        {
            yield return chip;
        }
        if (difficulty.ScrollVelocity?.Level is "light" or "hard" or "memory-like")
        {
            var level = difficulty.ScrollVelocity.Level;
            yield return new(UiText.Get("practice.sv_" + level), "#55475D", "chip.sv_" + level);
        }
        if (difficulty.Vibro is not null)
        {
            yield return new(UiText.Get("home.vibro"), "#694652", "home.vibro_hint");
        }
    }

    internal static IEnumerable<MapChip> Personal(PracticeEstimate? estimate, MapPracticeSnapshot? practice, bool includeInsufficient,
        string? tierOverride = null)
    {
        if (practice?.Achievement is "passed" or "almost" or "cleared")
        {
            yield return Achievement(practice.Achievement);
        }
        var tier = tierOverride ?? estimate?.Tier;
        if (tier is null && includeInsufficient && practice?.PeakSource is not null)
        {
            tier = "insufficient";
        }
        if (tier is "clearable" or "passable" or "dont-even-try" or "insufficient")
        {
            var fill = tier switch
            {
                "clearable" => "#354B42",
                "passable" => "#584838",
                "dont-even-try" => "#65546C",
                _ => "#494553"
            };
            yield return new(UiText.Get("practice.tier_" + tier), fill, "practice.hint_verbatim",
                PracticePresentation.WorkloadHint(tier, estimate, practice,
                    System.Globalization.CultureInfo.GetCultureInfo(UiText.CurrentLanguage)));
        }
    }

    internal static MapChip Achievement(string achievement, string clearTarget = "96% osu!stable") => new(UiText.Get("history." + achievement), achievement switch
    {
        "cleared" => "#325D45",
        "almost" => "#705744",
        "failed" => "#793B47",
        _ => "#494553"
    }, "history." + achievement + "_hint", clearTarget);

    internal static bool IsOverall(SkillMetric skill) => PracticePersonalization.IsOverall(skill);
}

internal sealed record ChartSkillChips(string? Peak, string? Limit, bool DisplayedPeak = false)
{
    internal static ChartSkillChips For(PracticeSuggestion suggestion) =>
        new(suggestion.PersonalPractice?.PeakSkill ?? PracticeAdvisor.MainSkill(suggestion.Variant?.Data ?? suggestion.Entry.Data),
            suggestion.Estimate?.Skill, suggestion.PersonalPractice?.PeakSource == PracticePersonalization.DisplayedSource);

    public IEnumerable<MapChip> Visible
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Peak))
            {
                yield return new(UiText.Format(DisplayedPeak ? "practice.displayed_peak" : "practice.main_value", Peak),
                    "#394A58", DisplayedPeak ? "chip.main_displayed" : "chip.main_skill");
            }
            if (!string.IsNullOrWhiteSpace(Limit))
            {
                yield return new(UiText.Format("practice.limiting_value", Limit), "#554254", "chip.limiting");
            }
        }
    }
}

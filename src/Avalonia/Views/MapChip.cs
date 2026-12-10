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
        var label = PlaybackModifiers.Label(play.Rate, stamp.Source == "etterna" ? null : stamp.Mods);
        foreach (var token in label.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Mod(token);
        }
    }

    internal static IEnumerable<MapChip> SelectedMap(LocalGameFrame frame)
    {
        var difficulty = frame.View.Difficulty;
        if (difficulty.Keys is > 0)
        {
            yield return Keys(difficulty.Keys.Value);
        }
        foreach (var mod in difficulty.ChartModLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Mod(mod);
        }
        if (difficulty.Practice is { Tier: "clearable" or "passable" or "dont-even-try" } estimate)
        {
            var fill = estimate.Tier switch
            {
                "clearable" => "#354B42",
                "passable" => "#584838",
                _ => "#63404A"
            };
            yield return new(UiText.Get("practice.tier_" + estimate.Tier), fill, "chip." + estimate.Tier);
        }
        var peak = frame.View.Skills.Where(s => !IsOverall(s) && s.Value is > 0 && double.IsFinite(s.Value.Value))
            .MaxBy(s => s.Value);
        foreach (var chip in new ChartSkillChips(peak?.Label, difficulty.Practice?.Skill).Visible)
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

    internal static bool IsOverall(SkillMetric skill) => string.Equals(skill.Label, "Overall", StringComparison.OrdinalIgnoreCase)
        || skill.Id is "skills.overall" or "overall";
}

internal sealed record ChartSkillChips(string? Peak, string? Limit)
{
    internal static ChartSkillChips For(PracticeSuggestion suggestion) =>
        new(PracticeAdvisor.MainSkill(suggestion.Variant?.Data ?? suggestion.Entry.Data), suggestion.Estimate?.Skill);

    public IEnumerable<MapChip> Visible
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Peak))
            {
                yield return new(UiText.Format("practice.main_value", Peak), "#394A58", "chip.main_skill");
            }
            if (!string.IsNullOrWhiteSpace(Limit))
            {
                yield return new(UiText.Format("practice.limiting_value", Limit), "#554254", "chip.limiting");
            }
        }
    }
}

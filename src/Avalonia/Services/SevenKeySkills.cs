using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class SevenKeySkills
{
    // Prism's public map API still uses historical Etterna slot names.
    // Stream/JackSpeed and the *Only slots are components of the merged axes.
    private static readonly (string Axis, string Label, string? TrackerSlot)[] _axes =
    [
        ("overall", "Overall", null),
        ("chordstream", "Chordstream", "jumpstream"),
        ("bracket", "Bracket", "handstream"),
        ("jack", "Jack", "chordjack"),
        ("technical", "Technical", null),
        ("delay", "Delay", "speed"),
        ("ln", "LN", null)
    ];

    public static IReadOnlyList<SkillMetric> Select(IReadOnlyList<SkillMetric> skills, bool trackerSlots = false)
    {
        var result = new List<SkillMetric>(_axes.Length);
        foreach (var (axis, label, slot) in _axes)
        {
            var id = "skills." + axis;
            var skill = skills.FirstOrDefault(item => item.Id == id);
            if (skill is null && trackerSlots && slot is not null)
            {
                skill = skills.FirstOrDefault(item => item.Id == "skills." + slot);
            }
            if (skill?.Value is double value && double.IsFinite(value) && value >= 0 && (axis != "ln" || value > 0))
            {
                result.Add(skill with
                {
                    Id = id,
                    Label = label
                });
            }
        }
        return result;
    }
}

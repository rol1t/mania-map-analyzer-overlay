using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record SetupPracticeFilters(SetupProfile Profile, ISet<string>? Played, bool Training, bool BrowseWithoutRating = false)
{
    internal bool Includes(CatalogChart entry, double? msd, double rate, double? holdRatio, string? skill)
    {
        if ((Profile.MinMsd is { } min && (msd is null || msd < (double)min)) ||
            (Profile.MaxMsd is { } max && (msd is null || msd > (double)max)))
        {
            return false;
        }

        var seconds = entry.Chart.LengthMs / (1000 * rate);
        if ((Profile.MinSeconds is { } lower && (seconds <= 0 || seconds < lower)) ||
            (Profile.MaxSeconds is { } upper && (seconds <= 0 || seconds > upper)))
        {
            return false;
        }

        if (Profile.NoteType != SetupNoteType.Any && Profile.NoteType != Classify(holdRatio))
        {
            return false;
        }

        var familiar = Played is not null && (Played.Contains(entry.Chart.Hash) || entry.Chart.Md5 is { } md5 && Played.Contains(md5) ||
            entry.Chart.OnlineId > 0 && Played.Contains("osu-" + entry.Chart.OnlineId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Profile.Familiarity switch
        {
            SetupFamiliarity.Familiar when Played is not null && !familiar => false,
            SetupFamiliarity.New when Played is not null && familiar => false,
            _ => !Training || Profile.Direction != SetupTraining.Skill || Profile.Skill is null || Profile.Skill == skill
        };
    }

    private static SetupNoteType Classify(double? ratio) => ratio switch
    {
        >= 0 and < .15 => SetupNoteType.Rice,
        >= .15 and <= .85 => SetupNoteType.Mixed,
        > .85 and <= 1 => SetupNoteType.LongNotes,
        _ => SetupNoteType.Any
    };
}

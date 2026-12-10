namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public enum SetupStep
{
    Data, Preparation, Goal, Ready
}
public enum SetupGoal
{
    Farm, Training, MapAnalysis
}
public enum SetupNoteType
{
    Any, Rice, Mixed, LongNotes
}
public enum SetupFamiliarity
{
    Any, New, Familiar
}
public enum SetupTraining
{
    Challenge, Skill, Dan
}
public enum SetupPreparationChoice
{
    None, Deferred, Started, Stopped
}

public sealed record SetupProgressLine(int Done, int Total, int Prepared, int Cached, int Skipped);

public sealed record SetupProgressSnapshot(string Phase, SetupProgressLine? Maps, SetupProgressLine? Plays,
    string? MapIssue, string? PlayIssue, int Missing, int Unsupported, int Unreadable);

public sealed record SetupProfile
{
    public decimal? MinMsd
    {
        get; init;
    }
    public decimal? MaxMsd
    {
        get; init;
    }
    public int? MinSeconds
    {
        get; init;
    }
    public int? MaxSeconds
    {
        get; init;
    }
    public double? Rate
    {
        get; init;
    }
    public SetupNoteType NoteType
    {
        get; init;
    }
    public SetupFamiliarity Familiarity
    {
        get; init;
    }
    public bool OnlyClearable
    {
        get; init;
    }
    public decimal TargetPp { get; init; } = 100;
    public SetupTraining Direction
    {
        get; init;
    }
    public string? Skill
    {
        get; init;
    }
    public string? TargetDan
    {
        get; init;
    }
}

public sealed record InitialSetup
{
    public SetupProgressSnapshot? LastProgress
    {
        get; init;
    }
    public bool ShowOnLaunch
    {
        get; init;
    }
    public bool Completed
    {
        get; init;
    }
    public bool PrepareMaps { get; init; } = true;
    public bool AnalyzePlays
    {
        get; init;
    }
    public string? Player
    {
        get; init;
    }
    public string[] Folders { get; init; } = [];
    public SetupGoal Goal
    {
        get; init;
    }
    public int FarmKeys { get; init; } = 4;
    public decimal? FarmTargetPp
    {
        get; init;
    }
    public PpRange? FarmRange
    {
        get; init;
    }
    public int TrainingKeys { get; init; } = 4;
    public FarmTarget? FarmTarget
    {
        get; init;
    }
    public Dictionary<int, SetupProfile> Farm { get; init; } = [];
    public Dictionary<int, SetupProfile> Training { get; init; } = [];
    public SetupStep Step
    {
        get; init;
    }
    public SetupPreparationChoice Preparation
    {
        get; init;
    }
    public bool? AutomaticHistory
    {
        get; init;
    }

    public SetupProfile Profile(SetupGoal goal, int keys) =>
        (goal == SetupGoal.Training ? Training : Farm).GetValueOrDefault(keys) ?? new();

    internal PpRange EffectiveFarmRange() => FarmRange?.Normalize() ??
        ((FarmTargetPp ?? Farm.GetValueOrDefault(FarmKeys)?.TargetPp) is { } oldTarget
            ? PpRange.FromOldTarget(oldTarget) : PpRange.Default);

    internal FarmTarget EffectiveFarmTarget() => FarmTarget?.Normalize() ?? new(EffectiveFarmRange().Minimum, 97m);

    internal InitialSetup Complete(bool? previousAutomaticHistory)
    {
        bool? automatic = false;
        if (AnalyzePlays && Preparation != SetupPreparationChoice.Stopped)
        {
            if (Preparation == SetupPreparationChoice.Started && !string.IsNullOrWhiteSpace(Player))
            {
                automatic = true;
            }
            else if (Preparation == SetupPreparationChoice.Deferred)
            {
                automatic = previousAutomaticHistory;
            }
        }

        return this with
        {
            Completed = true,
            ShowOnLaunch = false,
            AutomaticHistory = automatic,
            FarmRange = Goal == SetupGoal.Farm ? EffectiveFarmRange() : FarmRange,
            Step = SetupStep.Data
        };
    }

    public InitialSetup WithProfile(SetupGoal goal, int keys, SetupProfile value)
    {
        var profiles = new Dictionary<int, SetupProfile>(goal == SetupGoal.Training ? Training : Farm)
        {
            [keys] = value
        };
        return goal == SetupGoal.Training ? this with
        {
            Training = profiles
        } : this with
        {
            Farm = profiles
        };
    }
}

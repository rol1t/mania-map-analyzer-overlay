namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public enum HomePreset
{
    Balance, Discover, Results, Compact, Board
}

public sealed record HomeLayout
{
    public bool Widget { get; init; } = true;
    public bool Replay { get; init; } = true;
    public bool Profile { get; init; } = true;
    public bool Warmup { get; init; } = true;
    public bool Farm { get; init; } = true;
    public bool Pass { get; init; } = true;
    public bool MapsFirst
    {
        get; init;
    }
    public int Count { get; init; } = 3;
    public string? Accent
    {
        get; init;
    }

    public static HomeLayout Default(HomePreset preset) => new() { MapsFirst = preset == HomePreset.Discover };
}

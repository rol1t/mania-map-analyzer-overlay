using System;
using System.Collections.Immutable;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;

/// <summary>
/// Immutable analyzer input captured from one consistent tosu map snapshot.
/// The raw osu! file is kept intact so different analyzer engines can parse it
/// independently, while the metadata is available to the domain coordinator.
/// </summary>
public sealed record TosuBeatmapSnapshot
{
    public TosuBeatmapSnapshot(
        BeatmapIdentity identity,
        string rawBeatmap,
        TosuBeatmapMetadata metadata,
        double rate,
        ImmutableArray<string> mods,
        DateTimeOffset capturedAt)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(rawBeatmap);
        ArgumentNullException.ThrowIfNull(metadata);

        if (string.IsNullOrWhiteSpace(rawBeatmap))
        {
            throw new ArgumentException("The raw beatmap content cannot be empty.", nameof(rawBeatmap));
        }

        if (double.IsNaN(rate) || double.IsInfinity(rate) || rate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "The rate must be finite and positive.");
        }

        Identity = identity;
        RawBeatmap = rawBeatmap;
        Metadata = metadata;
        Rate = rate;
        Mods = mods.IsDefault ? [] : mods;
        CapturedAt = capturedAt;
    }

    public string? EtternaDifficulty
    {
        get; init;
    }

    public double? FinalAccuracy
    {
        get; init;
    }

    internal string? EtternaResultKey
    {
        get; init;
    }
    internal DateTimeOffset? FinalPlayedAt
    {
        get; init;
    }
    internal double? FinalRate
    {
        get; init;
    }

    public double? FinalMsd
    {
        get; init;
    }

    public TosuScoreJudgements? FinalJudgements
    {
        get; init;
    }

    public ImmutableArray<PlayAccuracyPoint> FinalAccuracyTimeline { get; init; } = [];

    public string? FinalClient
    {
        get; init;
    }

    internal double? FinalOd => FinalAccuracy is not null && Mods.Contains("DA") ? Metadata.OverallDifficulty : null;

    internal ImmutableDictionary<string, JsonElement> WithChartOptions(ImmutableDictionary<string, JsonElement> options)
    {
        if (EtternaDifficulty is not null)
        {
            options = options.SetItem("etternaChartDifficulty", JsonSerializer.SerializeToElement(EtternaDifficulty));
        }

        if (FinalAccuracy is not null && FinalMsd is null)
        {
            options = options
                .SetItem("finalAccuracy", JsonSerializer.SerializeToElement(FinalAccuracy.Value))
                .SetItem("finalJudgements", JsonSerializer.SerializeToElement(FinalJudgements?.ToArray()))
                .SetItem("finalClient", JsonSerializer.SerializeToElement(FinalClient))
                .SetItem("finalOd", JsonSerializer.SerializeToElement(FinalOd));
        }

        return options;
    }

    public BeatmapIdentity Identity
    {
        get;
    }

    public string RawBeatmap
    {
        get;
    }

    public TosuBeatmapMetadata Metadata
    {
        get;
    }

    public double Rate
    {
        get;
    }

    public ImmutableArray<string> Mods
    {
        get;
    }

    public DateTimeOffset CapturedAt
    {
        get;
    }
}

public readonly record struct TosuScoreJudgements(int Perfect, int Great, int Good, int Ok, int Meh, int Miss)
{
    internal long Total => (long)Perfect + Great + Good + Ok + Meh + Miss;

    internal int[] ToArray() => [Perfect, Great, Good, Ok, Meh, Miss];
}

/// <summary>
/// Metadata copied from tosu's v2 payload. These values are optional because
/// tosu can emit partial packets while changing screens.
/// </summary>
public sealed record TosuBeatmapMetadata
{
    public string Artist { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Mapper { get; init; } = string.Empty;
    public double? Bpm
    {
        get; init;
    }
    public double? StarRating
    {
        get; init;
    }
    public double? OverallDifficulty
    {
        get; init;
    }
    public double? CircleSize
    {
        get; init;
    }
    public double? ApproachRate
    {
        get; init;
    }
    public double? HealthDrain
    {
        get; init;
    }
    public string Mode { get; init; } = string.Empty;
    public string BackgroundPath { get; init; } = string.Empty;
}

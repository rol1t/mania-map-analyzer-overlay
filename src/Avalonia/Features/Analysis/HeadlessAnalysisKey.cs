using System;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

/// <summary>
/// Immutable typed beatmap identity used for headless analysis deduplication.
/// Includes the raw beatmap length so a re-fetched map with different content
/// is treated as a new analysis target.
/// </summary>
public sealed record HeadlessBeatmapKey(
    string BeatmapId,
    string StableKey,
    double Rate,
    string Mods,
    int RawBeatmapLength,
    double? FinalAccuracy = null,
    double? FinalMsd = null,
    TosuScoreJudgements? FinalJudgements = null,
    string? FinalClient = null,
    double? FinalOd = null,
    double? FinalRate = null,
    DateTimeOffset? FinalPlayedAt = null);

/// <summary>
/// Immutable typed scene generation identity. It intentionally omits the raw
/// beatmap length so a content-only refresh does not force scene recomposition.
/// </summary>
public sealed record HeadlessSceneKey(
    string StableKey,
    double Rate,
    string Mods,
    string ConfigurationVersion,
    string DefaultEngineId,
    string DefaultAlgorithm,
    int WidgetCount,
    string ConfigurationIdentity);

/// <summary>
/// Immutable typed key that identifies a full beatmap + effective configuration
/// analysis run. Equivalent to the legacy combined string key.
/// </summary>
public sealed record HeadlessAnalysisKey(
    HeadlessBeatmapKey BeatmapKey,
    HeadlessSceneKey SceneKey);

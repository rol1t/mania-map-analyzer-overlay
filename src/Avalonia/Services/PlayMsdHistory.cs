using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal enum PlaySaveStatus
{
    Unrated, Superseded, Stored, WriteFailed
}

internal sealed class PlayMsdHistory(string directory)
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    // The headless controller serializes its polls. Keep one independently
    // replaceable record per chart so updates never rewrite other results.
    public async Task<AnalysisSnapshot> ApplyAsync(
        TosuBeatmapSnapshot beatmap,
        AnalysisSnapshot analysis,
        CancellationToken cancellationToken)
    {
        return (await ApplyResultAsync(beatmap, analysis, cancellationToken).ConfigureAwait(false)).Snapshot;
    }

    internal async Task<(AnalysisSnapshot Snapshot, PlaySaveStatus Status)> ApplyResultAsync(
        TosuBeatmapSnapshot beatmap, AnalysisSnapshot analysis, CancellationToken cancellationToken)
    {
        var path = GetPath(beatmap);
        var saved = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
        var difficulty = analysis.Difficulty;
        if (beatmap.FinalAccuracy is not null)
        {
            difficulty = difficulty with
            {
                PerformanceDan = PlayDanRating.Estimate(beatmap, analysis),
                PerformanceAccuracyTimeline = beatmap.FinalAccuracyTimeline.Length > 1 ? beatmap.FinalAccuracyTimeline : null
            };
            analysis = analysis with
            {
                Difficulty = difficulty
            };
        }

        if (beatmap.FinalAccuracy is double accuracy && difficulty.PerformanceMsd is double msd)
        {
            var result = new PlayResult(msd, accuracy, beatmap.FinalRate ?? beatmap.Rate, difficulty.PerformanceProvider,
                beatmap.FinalPlayedAt ?? beatmap.CapturedAt, difficulty.PerformanceDan, difficulty.PerformanceAccuracyTimeline);
            if (IsValid(result) && (saved is null || result.CapturedAt >= saved.CapturedAt))
            {
                if (result != saved)
                {
                    var stored = await SaveAsync(path, result, cancellationToken).ConfigureAwait(false);
                    return (analysis, stored ? PlaySaveStatus.Stored : PlaySaveStatus.WriteFailed);
                }

                return (analysis, PlaySaveStatus.Stored);
            }
        }

        return (ApplySaved(analysis, saved), saved is not null && beatmap.FinalAccuracy is not null
            ? PlaySaveStatus.Superseded : PlaySaveStatus.Unrated);
    }

    internal async Task<AnalysisSnapshot> ApplySavedOsuAsync(int id, AnalysisSnapshot analysis, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return analysis;
        }

        var path = Path.Combine(directory, $"osu-{id.ToString(CultureInfo.InvariantCulture)}.json");
        return ApplySaved(analysis, await ReadAsync(path, cancellationToken).ConfigureAwait(false));
    }

    private static AnalysisSnapshot ApplySaved(AnalysisSnapshot analysis, PlayResult? saved)
    {
        return saved is null ? analysis : analysis with
        {
            Difficulty = analysis.Difficulty with
            {
                PerformanceMsd = saved.Msd,
                PerformanceAccuracy = saved.Accuracy,
                PerformanceRate = saved.Rate,
                PerformanceProvider = saved.Provider,
                PerformanceDan = saved.Dan,
                PerformanceAccuracyTimeline = saved.AccuracyTimeline
            }
        };
    }

    private string GetPath(TosuBeatmapSnapshot beatmap)
    {
        if (beatmap.EtternaDifficulty is not null)
        {
            var etternaHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(beatmap.Identity.Hash)));
            return Path.Combine(directory, $"etterna-{etternaHash}.json");
        }

        if (long.TryParse(beatmap.Identity.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            return Path.Combine(directory, $"osu-{id.ToString(CultureInfo.InvariantCulture)}.json");
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(beatmap.RawBeatmap)));
        return Path.Combine(directory, $"osu-local-{hash}.json");
    }

    private static async Task<PlayResult?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var result = await JsonSerializer.DeserializeAsync<PlayResult>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false);
            if (result is not null && IsValid(result))
            {
                return result;
            }

            AppLogger.Warning("Reading saved play MSD", $"Invalid result in '{path}'.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLogger.Warning("Reading saved play MSD", path, exception);
        }

        return null;
    }

    private async Task<bool> SaveAsync(string path, PlayResult result, CancellationToken cancellationToken)
    {
        var temporary = $"{path}.tmp-{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(result, _jsonOptions), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error("Saving play MSD", exception);
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warning("Cleaning temporary play MSD file", temporary, exception);
            }
        }
    }

    private static bool IsValid(PlayResult result) =>
        double.IsFinite(result.Msd) && result.Msd > 0 &&
        result.Accuracy is > 0 and <= 1 &&
        double.IsFinite(result.Rate) && result.Rate > 0 &&
        !string.IsNullOrWhiteSpace(result.Provider) &&
        result.CapturedAt != default;

    private sealed record PlayResult(
        double Msd,
        double Accuracy,
        double Rate,
        string Provider,
        DateTimeOffset CapturedAt,
        RankEstimate? Dan = null,
        IReadOnlyList<PlayAccuracyPoint>? AccuracyTimeline = null);
}

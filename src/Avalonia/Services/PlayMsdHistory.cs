using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal enum PlaySaveStatus
{
    Unrated, Superseded, Stored, WriteFailed
}

internal sealed class PlayMsdHistory(string directory)
{
    private static long _archiveRevision;
    internal static long ArchiveRevision => Interlocked.Read(ref _archiveRevision);

    internal string? Player
    {
        get; set;
    }
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions _summaryOptions = new(_jsonOptions)
    {
        Converters = { new SkipAccuracyTimeline() }
    };

    private sealed class SkipAccuracyTimeline : JsonConverter<IReadOnlyList<PlayAccuracyPoint>>
    {
        public override IReadOnlyList<PlayAccuracyPoint>? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<PlayAccuracyPoint> value, JsonSerializerOptions options) =>
            throw new NotSupportedException();
    }

    private sealed class ArchiveIndex
    {
        internal readonly SemaphoreSlim LoadGate = new(1, 1);
        internal Dictionary<Guid, PlayResult>? Plays;
        internal Dictionary<Guid, PlayResult>? WritesDuringLoad;
        internal IReadOnlyList<PlayResult>? Snapshot;
        internal IReadOnlyList<PlayResult> GetSnapshot() => Snapshot ??= Array.AsReadOnly(Plays!.Values.ToArray());
    }

    private static readonly ConcurrentDictionary<string, ArchiveIndex> _archives =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly ArchiveIndex _index = _archives.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), static _ => new());
    private SelectedPlay? _selectedPlay;
    private sealed record SelectedPlay(PlayResult Summary, PlayResult Full);

    // Called under the write gate after the replay has been atomically replaced on disk.
    private void IndexSavedReplay(PlayResult play)
    {
        var summary = play with
        {
            AccuracyTimeline = null
        };
        lock (_index)
        {
            if (_index.Plays is { } plays)
            {
                UpdateSummary(plays, summary);
                _index.Snapshot = null;
            }
            if (_index.WritesDuringLoad is { } changes)
            {
                changes[play.Replay!.Id] = summary;
            }
        }
        Interlocked.Increment(ref _archiveRevision);
    }

    private static void UpdateSummary(Dictionary<Guid, PlayResult> plays, PlayResult summary)
    {
        var id = summary.Replay!.Id;
        if (summary.Keys is > 0)
        {
            plays[id] = summary;
        }
        else
        {
            plays.Remove(id);
        }
    }

    // Live plays and background imports may use separate history instances.
    private static readonly SemaphoreSlim _writeGate = new(1, 1);
    public async Task<AnalysisSnapshot> ApplyAsync(
        TosuBeatmapSnapshot beatmap,
        AnalysisSnapshot analysis,
        CancellationToken cancellationToken)
    {
        return (await ApplyResultAsync(beatmap, analysis, cancellationToken).ConfigureAwait(false)).Snapshot;
    }

    internal async Task<(AnalysisSnapshot Snapshot, PlaySaveStatus Status)> ApplyResultAsync(
        TosuBeatmapSnapshot beatmap, AnalysisSnapshot analysis, CancellationToken cancellationToken, ReplayStamp? replay = null,
        EtternaScoreSsr? profile = null)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StoreResultAsync(beatmap, analysis, replay, profile, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<(AnalysisSnapshot Snapshot, PlaySaveStatus Status)> StoreResultAsync(TosuBeatmapSnapshot beatmap,
        AnalysisSnapshot analysis, ReplayStamp? replay, EtternaScoreSsr? profile, CancellationToken cancellationToken)
    {
        var path = GetPath(beatmap);
        var saved = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
        var difficulty = analysis.Difficulty;
        var isVibro = difficulty.Vibro is not null || replay?.HasVibroTitle == true;
        if (beatmap.FinalAccuracy is not null)
        {
            difficulty = difficulty with
            {
                PerformanceDan = difficulty.PerformancePassed == false || isVibro ? null : PlayDanRating.Estimate(beatmap, analysis),
                PerformanceAccuracyTimeline = beatmap.FinalAccuracyTimeline.Length > 1 ? beatmap.FinalAccuracyTimeline : null
            };
            analysis = analysis with
            {
                Difficulty = difficulty
            };
        }

        if (beatmap.FinalAccuracy is double accuracy && (difficulty.PerformanceMsd is > 0 || difficulty.PerformancePassed.HasValue))
        {
            var result = new PlayResult(difficulty.PerformanceMsd, accuracy, beatmap.FinalRate ?? beatmap.Rate, difficulty.PerformanceProvider,
                beatmap.FinalPlayedAt ?? beatmap.CapturedAt, difficulty.PerformanceDan, difficulty.PerformanceAccuracyTimeline,
                difficulty.PerformancePassed, replay, Path.GetFileNameWithoutExtension(path), difficulty.Keys, profile, StableAccuracy(beatmap), beatmap.FinalJudgements, isVibro);
            if (replay is not null && IsValid(result))
            {
                if (!await SaveAsync(ReplayPath(replay.Id), result, cancellationToken).ConfigureAwait(false))
                {
                    return (analysis, PlaySaveStatus.WriteFailed);
                }

                IndexSavedReplay(result);
                if (!await SavePlayerLatestAsync(path, result, cancellationToken).ConfigureAwait(false))
                {
                    return (analysis, PlaySaveStatus.WriteFailed);
                }
            }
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

    internal static double? StableAccuracy(TosuBeatmapSnapshot beatmap) =>
        beatmap.EtternaDifficulty is null && beatmap.FinalJudgements is { } judgements ? StableAccuracy(judgements) : null;

    internal static double? StableAccuracy(TosuScoreJudgements j) =>
        j.Total > 0
            ? (300d * j.Perfect + 300d * j.Great + 200d * j.Good + 100d * j.Ok + 50d * j.Meh) / (300d * j.Total)
            : null;

    private string ReplayPath(Guid id) => Path.Combine(directory, "lazer-replays", id.ToString("N") + ".json");

    private string PlayerPath(string path, string player) => Path.Combine(directory, "players",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(player.ToUpperInvariant()))), Path.GetFileName(path));

    private async Task<bool> SavePlayerLatestAsync(string path, PlayResult result, CancellationToken token)
    {
        var scoped = PlayerPath(path, result.Replay!.Player);
        var previous = await ReadAsync(scoped, token).ConfigureAwait(false);
        return previous?.CapturedAt > result.CapturedAt || await SaveAsync(scoped, result, token).ConfigureAwait(false);
    }

    internal async Task<PlaySaveStatus?> RestoreImportedAsync(ReplayStamp replay, TosuBeatmapSnapshot beatmap, CancellationToken token,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate)
    {
        await _writeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var archived = await ReadAsync(ReplayPath(replay.Id), token).ConfigureAwait(false);
            var path = GetPath(beatmap);
            if (archived is null || !replay.MatchesStoredAnalysis(archived.Replay) || archived.CapturedAt != beatmap.CapturedAt ||
                archived.Accuracy != beatmap.FinalAccuracy || archived.Rate != beatmap.Rate ||
                archived.Chart != Path.GetFileNameWithoutExtension(path))
            {
                return null;
            }
            var original = archived;
            archived = archived with
            {
                Replay = replay
            };
            if (archived.NeedsVibroCheck)
            {
                var practice = await PracticeChartCatalog.ReadAsync(replay.ChartHash, beatmap.Rate,
                    _ => Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes(beatmap.RawBeatmap)), calculate, token).ConfigureAwait(false);
                if (practice is null)
                {
                    return null;
                }
                archived = archived with
                {
                    IsVibro = practice.Vibro is not null,
                    Dan = practice.Vibro is null ? archived.Dan : null
                };
            }
            if ((archived.Judgements is null || archived.StableAccuracy is null) && beatmap.FinalJudgements is { Total: > 0 } counts)
            {
                archived = archived with
                {
                    StableAccuracy = StableAccuracy(beatmap),
                    Judgements = counts
                };
            }
            if (original != archived)
            {
                if (!await SaveAsync(ReplayPath(replay.Id), archived, token).ConfigureAwait(false))
                {
                    return PlaySaveStatus.WriteFailed;
                }
                IndexSavedReplay(archived);
            }
            var scoped = await ReadAsync(PlayerPath(path, replay.Player), token).ConfigureAwait(false);
            if ((scoped is null || scoped.CapturedAt < archived.CapturedAt ||
                (scoped.CapturedAt == archived.CapturedAt && (scoped.Replay != replay || scoped.IsVibro != archived.IsVibro))) &&
                !await SaveAsync(PlayerPath(path, replay.Player), archived, token).ConfigureAwait(false))
            {
                return PlaySaveStatus.WriteFailed;
            }
            var saved = await ReadAsync(path, token).ConfigureAwait(false);
            if (saved is not null && (saved.CapturedAt > archived.CapturedAt ||
                (saved.CapturedAt == archived.CapturedAt && saved.Replay == replay && saved.IsVibro == archived.IsVibro)))
            {
                return PlaySaveStatus.Superseded;
            }
            return await SaveAsync(path, archived, token).ConfigureAwait(false) ? PlaySaveStatus.Stored : PlaySaveStatus.WriteFailed;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    internal async Task<AnalysisSnapshot> ApplySavedOsuAsync(int id, AnalysisSnapshot analysis, CancellationToken cancellationToken)
    {
        var key = id > 0 ? id.ToString(CultureInfo.InvariantCulture) : analysis.Beatmap.Id;
        if (id <= 0 && !(key.Length == 70 && key.StartsWith("local-", StringComparison.Ordinal) && key[6..].All(Uri.IsHexDigit)))
        {
            return analysis;
        }

        var path = Path.Combine(directory, $"osu-{key}.json");
        if (!string.IsNullOrWhiteSpace(Player))
        {
            return ApplySaved(analysis, await ReadAsync(PlayerPath(path, Player), cancellationToken).ConfigureAwait(false));
        }
        return ApplySaved(analysis, await ReadAsync(path, cancellationToken).ConfigureAwait(false));
    }

    internal async Task<AnalysisSnapshot> ApplySavedLocalAsync(TosuBeatmapSnapshot map, AnalysisSnapshot snapshot, CancellationToken token)
    {
        var path = GetPath(map);
        var player = Player;
        return ApplySaved(snapshot, await ReadAsync(string.IsNullOrWhiteSpace(player) ? path : PlayerPath(path, player), token).ConfigureAwait(false));
    }

    internal async Task<AnalysisSnapshot> ApplySelectedPlayAsync(AnalysisSnapshot snapshot, PlayResult? summary, CancellationToken token)
    {
        if (summary?.Replay is not { } replay)
        {
            return snapshot;
        }
        if (Volatile.Read(ref _selectedPlay) is { } selected && ReferenceEquals(selected.Summary, summary))
        {
            return ApplySaved(snapshot, selected.Full);
        }
        var saved = await ReadAsync(ReplayPath(replay.Id), token).ConfigureAwait(false);
        var full = saved?.Replay == replay && saved.CapturedAt == summary.CapturedAt && saved.Accuracy == summary.Accuracy &&
            saved.Msd == summary.Msd && saved.Rate == summary.Rate ? saved : summary;
        Volatile.Write(ref _selectedPlay, new(summary, full));
        return ApplySaved(snapshot, full);
    }

    private static AnalysisSnapshot ApplySaved(AnalysisSnapshot analysis, PlayResult? saved)
    {
        return saved is null ? analysis : analysis with
        {
            Difficulty = analysis.Difficulty with
            {
                PerformanceMsd = saved.Msd,
                PerformanceAccuracy = saved.Accuracy,
                PerformanceDisplayAccuracy = saved.Replay?.Source != "lazer" &&
                    AttemptOutcomes.AchievementAccuracy(saved) is { } thresholdAccuracy
                    ? ChartHistory.AccuracyForDisplay(thresholdAccuracy, AttemptOutcomes.ClearAccuracy(saved)) : null,
                PerformanceStableAccuracy = saved.Replay?.Source == "lazer" && AttemptOutcomes.StableAccuracy(saved) is { } stableAccuracy
                    ? ChartHistory.AccuracyForDisplay(stableAccuracy, AttemptOutcomes.OsuClear) : null,
                PerformancePassed = saved.Passed,
                PerformanceRate = saved.Rate,
                PerformanceMods = saved.Replay?.Source == "etterna" ? null : saved.Replay?.Mods,
                PerformanceProvider = saved.Provider,
                PerformanceDan = saved.VerifiedDan,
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
            return Path.Combine(directory, $"{(beatmap.FinalClient == "stable" ? "stable" : "osu")}-{id.ToString(CultureInfo.InvariantCulture)}.json");
        }

        return Path.Combine(directory, $"{(beatmap.FinalClient == "stable" ? "stable" : "osu")}-{LocalChartId(beatmap.RawBeatmap)}.json");
    }

    internal static string LocalChartId(string raw) => "local-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static async Task<PlayResult?> ReadAsync(string path, CancellationToken cancellationToken, bool summaryOnly = false,
        bool logErrors = true)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            PlayResult? result;
            if (summaryOnly)
            {
                // The summary converter skips a potentially large accuracy trace.
                // It needs a complete JSON payload because Utf8JsonReader.Skip throws on partial stream buffers.
                var content = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                result = JsonSerializer.Deserialize<PlayResult>(content, _summaryOptions);
            }
            else
            {
                await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                result = await JsonSerializer.DeserializeAsync<PlayResult>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false);
            }
            if (result is not null && IsValid(result))
            {
                if (result.Replay is { } stamp)
                {
                    var version = LocalAnalysisVersions.NormalizeReplay(stamp.Calculator);
                    if (version != stamp.Calculator)
                    {
                        result = result with
                        {
                            Replay = stamp with
                            {
                                Calculator = version
                            }
                        };
                    }
                }
                return result.Replay?.HasVibroTitle == true ? result with
                {
                    IsVibro = true,
                    Dan = null
                } : result;
            }

            if (logErrors)
            {
                AppLogger.Warning("Reading saved play MSD", $"Invalid result in '{path}'.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            if (logErrors)
            {
                AppLogger.Warning("Reading saved play MSD", path, exception);
            }
        }

        return null;
    }

    private static async Task<bool> SaveAsync(string path, PlayResult result, CancellationToken cancellationToken)
    {
        var temporary = $"{path}.tmp-{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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
        (result.Msd is double msd ? double.IsFinite(msd) && msd > 0 : result.Passed.HasValue) &&
        double.IsFinite(result.Accuracy) && result.Accuracy <= 1 && (result.Accuracy >= 0 || result.Replay?.Source == "etterna") &&
        double.IsFinite(result.Rate) && result.Rate > 0 &&
        !string.IsNullOrWhiteSpace(result.Provider) &&
        result.CapturedAt != default;

    internal sealed record PlayResult(
        double? Msd,
        double Accuracy,
        double Rate,
        string Provider,
        DateTimeOffset CapturedAt,
        RankEstimate? Dan = null,
        IReadOnlyList<PlayAccuracyPoint>? AccuracyTimeline = null,
        bool? Passed = null, ReplayStamp? Replay = null, string? Chart = null, int? Keys = null, EtternaScoreSsr? Profile = null, double? StableAccuracy = null, TosuScoreJudgements? Judgements = null, bool? IsVibro = null)
    {
        internal bool NeedsVibroCheck => Dan is not null && IsVibro is null && Replay?.HasVibroTitle != true;
        internal RankEstimate? VerifiedDan => IsVibro == false && Replay?.HasVibroTitle != true ? Dan : null;
    }

    internal async Task<bool> ArchivedEqualsAsync(ReplayStamp stamp, EtternaScoreSsr? profile, double? msd, double accuracy, CancellationToken token)
    {
        var old = await ReadAsync(ReplayPath(stamp.Id), token).ConfigureAwait(false);
        return old?.Replay == stamp && !old.NeedsVibroCheck && old.Msd == msd && old.Accuracy == accuracy &&
            (old.Profile is null ? profile is null : profile is not null && old.Profile.Wife == profile.Wife &&
            old.Profile.Overall == profile.Overall && old.Profile.Skills.SequenceEqual(profile.Skills));
    }

    internal async Task<IReadOnlyList<PlayResult>> ReadArchiveAsync(CancellationToken token, bool reload = false, bool verifyVibro = true)
    {
        token.ThrowIfCancellationRequested();
        if (!verifyVibro)
        {
            // Offline diagnostics use an independent read-only scan. They must
            // not seed the shared archive cache with partially verified rows.
            return (await LoadArchiveAsync(token, verifyVibro: false).ConfigureAwait(false)).Values.ToArray();
        }
        lock (_index)
        {
            if (!reload && _index.Plays is not null)
            {
                return _index.GetSnapshot();
            }
        }

        await _index.LoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (_index)
            {
                if (!reload && _index.Plays is not null)
                {
                    return _index.GetSnapshot();
                }
                _index.WritesDuringLoad = [];
            }
            var plays = await LoadArchiveAsync(token).ConfigureAwait(false);
            lock (_index)
            {
                foreach (var summary in _index.WritesDuringLoad.Values)
                {
                    UpdateSummary(plays, summary);
                }
                _index.Plays = plays;
                _index.Snapshot = null;
                if (reload)
                {
                    Interlocked.Increment(ref _archiveRevision);
                }
                return _index.GetSnapshot();
            }
        }
        finally
        {
            lock (_index)
            {
                _index.WritesDuringLoad = null;
            }
            _index.LoadGate.Release();
        }
    }

    private async Task<Dictionary<Guid, PlayResult>> LoadArchiveAsync(CancellationToken token, bool verifyVibro = true)
    {
        var archive = Path.Combine(directory, "lazer-replays");
        var plays = new Dictionary<Guid, PlayResult>();
        var checkedCharts = new Dictionary<(string Hash, double Rate), bool?>();
        if (Directory.Exists(archive))
        {
            foreach (var file in Directory.EnumerateFiles(archive, "*.json"))
            {
                token.ThrowIfCancellationRequested();
                if (await ReadAsync(file, token, summaryOnly: true, logErrors: verifyVibro).ConfigureAwait(false) is { Replay: not null, Keys: > 0 } play)
                {
                    if (verifyVibro && play.NeedsVibroCheck && play.Replay.Source != "etterna")
                    {
                        var key = (play.Replay.ChartHash, play.Rate);
                        if (!checkedCharts.TryGetValue(key, out var vibro))
                        {
                            vibro = await PracticeChartCatalog.CachedVibroAsync(key.ChartHash, key.Rate, token).ConfigureAwait(false);
                            checkedCharts[key] = vibro;
                        }
                        play = play with
                        {
                            IsVibro = vibro
                        };
                    }
                    plays[play.Replay.Id] = play;
                }
            }
        }
        return plays;
    }
}

internal sealed record ReplayStamp(Guid Id, string ChartHash, string ReplayHash, string Calculator, string Player, string Mods, bool Passed,
    string Title, long TotalScore, string Source = "lazer")
{
    public string? BeatmapMd5
    {
        get; init;
    }
    public string? ModSettingsKey
    {
        get; init;
    }
    public bool ModsKnown { get; init; } = true;

    internal bool MatchesStoredAnalysis(ReplayStamp? stored) => stored is not null &&
        (stored.BeatmapMd5 is null || BeatmapMd5 is null || stored.BeatmapMd5.Equals(BeatmapMd5, StringComparison.OrdinalIgnoreCase)) &&
        (stored.ModSettingsKey is null || ModSettingsKey is null || stored.ModSettingsKey == ModSettingsKey) &&
        (stored with
        {
            BeatmapMd5 = BeatmapMd5,
            ModSettingsKey = ModSettingsKey,
            ModsKnown = ModsKnown
        }) == this;

    internal bool HasVibroTitle
    {
        get
        {
            if (string.IsNullOrEmpty(Title))
            {
                return false;
            }
            var separator = Title.IndexOf(" – ", StringComparison.Ordinal);
            return Title.AsSpan(separator < 0 ? 0 : separator + 3).Contains("vibro", StringComparison.OrdinalIgnoreCase);
        }
    }
}

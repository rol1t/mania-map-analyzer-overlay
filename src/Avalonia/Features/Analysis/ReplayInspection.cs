using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record ReplayInspection(string Message, int[]? Counts = null, int? Combo = null, ReplayBreakdown? Timing = null)
{
    internal double? StableAccuracy => Counts is [var perfect, var great, var good, var ok, var meh, var miss]
        ? PlayMsdHistory.StableAccuracy(new TosuScoreJudgements(perfect, great, good, ok, meh, miss)) : null;

    internal static async Task<ReplayInspection> LoadAsync(Play play, CancellationToken token)
    {
        var stamp = play.Replay!;
        var counts = play.Judgements?.ToArray();
        try
        {
            if (stamp.Source == "etterna")
            {
                if (LocalGames.Root(LocalGame.Etterna) is not { } root)
                {
                    return new("missing", counts);
                }
                var score = new EtternaLibrary(root).Scores(token).FirstOrDefault(s => s.ScoreKey == stamp.ReplayHash &&
                    s.ChartKey == stamp.ChartHash && LocalGames.ArchiveId("Etterna/" + s.ProfileId + "/" + s.ScoreKey) == stamp.Id);
                if (score is null)
                {
                    return new("missing", counts);
                }
                counts = score.Judgements;
                if (!EtternaReplayData.ValidScoreKey(score.ScoreKey))
                {
                    return new("native_missing", counts);
                }
                var clock = EtternaReplayData.ReadClock(root, score.ChartKey, out var timingRevision);
                var full = Path.Combine(root, "Save", "ReplaysV2", score.ScoreKey);
                var input = Path.Combine(root, "Save", "InputData", score.ScoreKey);
                var revisions = new List<string> { timingRevision };
                foreach (var path in new[] { full, input, input + "z" })
                {
                    var file = new FileInfo(path);
                    if (file.Exists && file.Length is > 0 and <= 33554432)
                    {
                        await using var stream = file.OpenRead();
                        revisions.Add(Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)));
                    }
                    else
                    {
                        revisions.Add("");
                    }
                }
                return await CachedAsync(play, counts, string.Join("|", revisions), () =>
                {
                    var native = EtternaReplayData.Read(root, score, play.Keys!.Value, clock, token);
                    return Task.FromResult(new ReplayInspection(native is null ? "native_missing" : "native", counts, Timing: native));
                }, token).ConfigureAwait(false);
            }

            if (stamp.Source == "stable")
            {
                if (LocalGames.Root(LocalGame.Stable) is not { } root)
                {
                    return new("missing", counts);
                }
                var lib = new StableLibrary(root);
                var score = lib.Scores(token).FirstOrDefault(s => s.ArchiveId == stamp.Id);
                if (score is null)
                {
                    return new("missing", counts);
                }
                counts = score.Counts.ToArray();
                if (score.ReplayPath is not { } path || new FileInfo(path).Length is <= 0 or > 33554432)
                {
                    return new("missing", counts);
                }
                var replayBytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                return await CachedAsync(play, counts, Convert.ToHexString(SHA256.HashData(replayBytes)), async () =>
                {
                    if (!lib.ReadCharts(token).TryGetValue(score.Hash, out var chart))
                    {
                        return new("missing", counts);
                    }
                    var replay = StableOsrReplayReader.Read(replayBytes);
                    if (replay.Metadata.PlayedAt != score.At || !string.Equals(replay.Metadata.BeatmapHash, score.Hash, StringComparison.OrdinalIgnoreCase))
                    {
                        return new("mismatch", counts);
                    }
                    var bytes = await StableLibrary.ReadChartAsync(chart, token).ConfigureAwait(false);
                    return Inspect(play, counts, bytes, replay);
                }, token).ConfigureAwait(false);
            }

            using var lazer = new LazerLibrary(LazerLocalReplays.DefaultStorage());
            var replayPath = lazer.FilePath(stamp.ReplayHash);
            if (!File.Exists(replayPath) && counts is null)
            {
                var local = lazer.FindReplay(stamp.Id);
                counts = local?.Score.Judgements.ToArray();
                replayPath = local?.ReplayPath;
            }
            if (replayPath is null || !File.Exists(replayPath))
            {
                return new("missing", counts);
            }
            return await CachedAsync(play, counts, Path.GetFileName(replayPath), async () =>
            {
                var bytes = await lazer.ReadChartAsync(stamp.ChartHash, token).ConfigureAwait(false);
                var replay = bytes is null ? null : await LazerLocalReplays.ReadReplayAsync(replayPath, LocalBeatmapChecksum.BeatmapChecksum(bytes), token).ConfigureAwait(false);
                return Inspect(play, counts, bytes, replay);
            }, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ReplayAnalysisException or InvalidDataException or
            ArgumentException or InvalidOperationException or System.Xml.XmlException or FormatException or OverflowException or
            Microsoft.Data.Sqlite.SqliteException or Realms.Exceptions.RealmException or System.Text.Json.JsonException)
        {
            AppLogger.Warning("Opening local replay details", ex.Message);
            return new("unreadable", counts);
        }
    }

    private static Task<ReplayInspection> CachedAsync(Play play, int[]? counts, string revision,
        Func<Task<ReplayInspection>> inspect, CancellationToken token) =>
        ReadOrInspectAsync(Path.Combine(AppPaths.DataDirectory, "replay-details"), LocalAnalysisVersions.Timing, play, counts, revision, inspect, token);

    internal static async Task<ReplayInspection> ReadOrInspectAsync(string directory, string timingVersion, Play play, int[]? counts,
        string sourceRevision, Func<Task<ReplayInspection>> inspect, CancellationToken token)
    {
        var stamp = play.Replay!;
        var key = JsonSerializer.SerializeToUtf8Bytes(new
        {
            timingVersion,
            stamp.Id,
            stamp.Source,
            stamp.ChartHash,
            stamp.Mods,
            play.Rate,
            play.Keys,
            play.Passed,
            counts,
            sourceRevision
        });
        var path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(key)) + ".json");
        if (await AnalysisCacheFile.ReadAsync<ReplayInspection>(path, token).ConfigureAwait(false) is { Timing.Notes.Count: > 0 } saved)
        {
            return saved;
        }
        var result = await inspect().ConfigureAwait(false);
        if (result.Timing is not null)
        {
            await AnalysisCacheFile.WriteAsync(path, result, token).ConfigureAwait(false);
        }
        return result;
    }

    private static ReplayInspection Inspect(Play play, int[]? counts, byte[]? bytes, StableOsrReplay? replay)
    {
        if (bytes is null || replay is null)
        {
            return new("missing", counts);
        }
        var stable = play.Replay!.Source == "stable";
        var meta = replay.Metadata;
        counts ??= [meta.PerfectCount, meta.GreatCount, meta.GoodCount, meta.OkCount, meta.MehCount, meta.MissCount];
        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var map = OsuBeatmapParser.Parse(raw, meta.BeatmapHash);
        var mods = play.Replay.Mods.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (map.KeyCount != play.Keys || play.Rate is < .5 or > 2 || LazerPlayRating.ChartOd(raw) is not (>= 0 and <= 10 and double od) ||
            !LazerBeatmapFeed.SupportsMods(mods.Where(m => !stable || m != "V2")) || mods.Contains("MR"))
        {
            return new("unsupported", counts, meta.MaxCombo);
        }
        return InspectOsu(map, replay.InputEvents, play, counts, meta.MaxCombo, od, stable);
    }

    internal static ReplayInspection InspectOsu(OsuManiaBeatmap map, IReadOnlyList<ReplayInputEvent> inputs,
        Play play, int[] counts, int combo, double od, bool stable)
    {
        if (inputs.Count == 0 || counts.Sum() == 0)
        {
            return new("missing", counts, combo);
        }
        var taps = map.HasLongNotes ? new OsuManiaBeatmap(map.BeatmapHash, map.KeyCount,
            map.HitObjects.Select(n => new OsuManiaHitObject(n.Id, n.StartTimeMs, n.Column, false))) : map;
        var judged = LazerPlayRating.JudgePresses(taps, inputs, od, play.Rate, stable);
        // Failed scores can end mid-chord. Never label the unplayed tail as misses.
        var limit = play.Passed == true ? judged.Length : Math.Min(counts.Sum(), judged.Length);
        var notes = new List<ReplayNote>(limit);
        var reconstructed = new int[6];
        foreach (var hit in judged.Take(limit))
        {
            var (index, credit) = hit.Judgement switch
            {
                ReplayJudgement.Perfect => (0, 300),
                ReplayJudgement.Great => (1, 300),
                ReplayJudgement.Good => (2, 200),
                ReplayJudgement.Ok => (3, 100),
                ReplayJudgement.Meh => (4, 50),
                _ => (5, 0)
            };
            reconstructed[index]++;
            notes.Add(new(Math.Max(0, hit.ExpectedMapTimeMs / (1000 * play.Rate)), hit.Column, hit.OffsetMs / play.Rate, credit / 300d));
        }
        var matches = !map.HasLongNotes && reconstructed.SequenceEqual(counts);
        if (!matches && (play.Passed != true || notes.Count == reconstructed[5]))
        {
            return new("mismatch", counts, combo);
        }
        return new(matches ? "verified" : "estimated", counts, combo, ReplayBreakdown.Build(notes, map.KeyCount, false));
    }
}

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed partial class LazerPlayRating(
    LazerLibrary library, PlayMsdHistory history,
    Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate)
{
    public async Task<string?> RateAsync(LazerCompletedPlay play, Action<string> report, CancellationToken cancellationToken, string? owner = null)
    {
        LocalLazerScore? local = null;
        // The activity message and the Realm commit may arrive in either order.
        foreach (var delayMs in new[] { 0, 250, 500, 1000, 2000, 3000, 4000 })
        {
            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            local = library.FindScore(play);
            if (local is not null)
            {
                break;
            }
        }
        if (local is null)
        {
            return "tracker.score_not_found";
        }
        if (owner is not null && !string.Equals(owner, local.Player, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var stamp = Stamp(local, LazerReplayImport.InstalledVersion.Value);
        var result = await RateScoreAsync(play, local, stamp, cancellationToken, report).ConfigureAwait(false);
        return result == "tracker.replay_cached" ? "tracker.score_saved" : result;
    }

    internal Task<string> ImportAsync(IndexedLazerReplay entry, string calculatorVersion, CancellationToken token)
    {
        var local = entry.Local;
        var score = local.Score;
        var id = entry.ChartId > 0 ? entry.ChartId.ToString(CultureInfo.InvariantCulture) : string.Empty;
        var map = new LazerSelection(new BeatmapSnapshot { Id = id }, entry.ChartId, score.Rate, null,
            LazerBeatmapFeed.SupportsMods(score.Mods) && score.Rate is >= 0.5 and <= 2, score.BeatmapHash, string.Join(',', score.Mods),
            score.ModSettingsKey, score.ModsKnown);
        var stamp = Stamp(local, calculatorVersion);
        return RateScoreAsync(new(map, score.EndedAt, score.EndedAt), local, stamp, token);
    }

    private static ReplayStamp Stamp(LocalLazerScore local, string version) => new(local.Id, local.ChartHash,
        File.Exists(local.ReplayPath) ? Path.GetFileName(local.ReplayPath)! : string.Empty, version, local.Player,
        string.Join(',', local.Score.Mods), local.Passed, local.ChartTitle, local.TotalScore)
    {
        ModSettingsKey = local.Score.ModSettingsKey,
        ModsKnown = local.Score.ModsKnown
    };

    private async Task<string> RateScoreAsync(LazerCompletedPlay play, LocalLazerScore local,
        ReplayStamp stamp, CancellationToken cancellationToken, Action<string>? report = null)
    {
        var map = play.Map;
        var score = local.Score;
        var bytes = await library.ReadChartAsync(local.ChartHash, cancellationToken).ConfigureAwait(false);

        if (bytes is null)
        {
            return "tracker.local_chart_missing";
        }

        var checksum = LocalBeatmapChecksum.BeatmapChecksum(bytes);
        if ((map.OnlineId > 0 && !LocalBeatmapChecksum.MatchesBeatmapHash(checksum, map.BeatmapHash)) ||
            !LocalBeatmapChecksum.MatchesBeatmapHash(checksum, score.BeatmapHash))
        {
            AppLogger.Warning("Matching lazer score and beatmap", $"osu! returned a different revision for chart {map.OnlineId}.");
            return "tracker.score_map_changed";
        }
        stamp = stamp with
        {
            BeatmapMd5 = checksum
        };

        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if (!ManiaMode().IsMatch(raw))
        {
            return "tracker.score_unrated";
        }

        var scoringInput = new TosuBeatmapSnapshot(new BeatmapIdentity(map.Beatmap.Id, map.BeatmapHash, map.Beatmap.SetId),
            raw, new TosuBeatmapMetadata(), score.Rate, [.. score.Mods], score.EndedAt)
        {
            FinalJudgements = score.Judgements,
            FinalAccuracy = score.Accuracy,
            FinalClient = "lazer"
        };
        if (await history.RestoreImportedAsync(stamp, scoringInput, cancellationToken, calculate).ConfigureAwait(false) is { } restored)
        {
            return restored == PlaySaveStatus.WriteFailed ? "tracker.score_not_saved" : "tracker.replay_cached";
        }

        report?.Invoke("tracker.score_calculating");
        var parsed = OsuBeatmapParser.Parse(raw, checksum);
        var od = ChartOd(raw) ?? map.Beatmap.OverallDifficulty;
        var holdRatio = parsed.HitObjects.Count(item => item.IsLongNote) / (double)Math.Max(1, parsed.HitObjects.Length);
        ReplayTiming? timing = null;
        LazerPlayMsdResult? msd = null;
        if (local.Passed && map is { SupportedMods: true, Rate: >= 0.5 and <= 2 })
        {
            timing = await TryReadReplayAsync(score, local.ReplayPath, checksum, parsed, od, cancellationToken).ConfigureAwait(false);
            msd = await calculate(new(raw, score.Accuracy, score.Judgements.ToArray(), score.Mods,
                parsed.KeyCount, holdRatio, od, score.Rate, timing?.Offsets), cancellationToken).ConfigureAwait(false);
        }
        var rating = msd?.Chart?.Rating;
        var result = new AnalysisSnapshot
        {
            Beatmap = map.Beatmap with { OverallDifficulty = od },
            Ranks = rating?.Ranks ?? [],
            Skills = rating?.Skills ?? [],
            Difficulty = new()
            {
                Keys = parsed.KeyCount,
                Vibro = msd?.Chart?.Vibro,
                LnPercent = holdRatio * 100,
                PerformanceMsd = msd?.Msd is > 0 ? msd.Msd : null,
                PerformancePassed = local.Passed,
                PerformanceAccuracy = score.Accuracy,
                PerformanceRate = score.Rate,
                PerformanceMods = string.Join(',', score.Mods),
                PerformanceProvider = msd?.Msd is not > 0 ? "osu!lazer" : msd.UsedReplay ? "MinaCalc · replay" : "MinaCalc · estimate"
            }
        };
        scoringInput = scoringInput with
        {
            FinalAccuracyTimeline = timing?.Accuracy ?? []
        };
        var (_, status) = await history.ApplyResultAsync(scoringInput, result, cancellationToken, stamp, msd?.Profile).ConfigureAwait(false);
        if (status == PlaySaveStatus.WriteFailed)
        {
            return "tracker.score_not_saved";
        }
        if (status != PlaySaveStatus.Stored)
        {
            return status == PlaySaveStatus.Superseded ? "tracker.score_superseded" : "tracker.score_unrated";
        }
        AppLogger.Info("Rated lazer score", $"Source=local, score {score.Id}, beatmap {map.OnlineId}, replay timings={timing is not null}.");
        return "tracker.score_saved";
    }

    private static async Task<ReplayTiming?> TryReadReplayAsync(OsuSubmittedScore score, string? replayPath, string checksum,
        OsuManiaBeatmap parsed, double? od, CancellationToken cancellationToken)
    {
        if (parsed.KeyCount != 4 || parsed.HasLongNotes || score.Mods.Contains("MR") || od is not (>= 0 and <= 10))
        {
            AppLogger.Debug("Rating an osu!lazer replay", $"Score {score.Id}: exact timing is supported for 4K rice without Mirror, at OD 0–10.");
            return null;
        }

        if (replayPath is not null)
        {
            var replay = await LazerLocalReplays.ReadReplayAsync(replayPath, checksum, cancellationToken).ConfigureAwait(false);
            if (replay is not null)
            {
                return RecoverRiceTiming(parsed, replay.InputEvents, score.Judgements, od.Value, score.Rate);
            }
        }
        return null;
    }

    internal static bool IsMania(string raw) => ManiaMode().IsMatch(raw);

    internal static ReplayTiming? RecoverRiceTiming(OsuManiaBeatmap map, IReadOnlyList<ReplayInputEvent> inputs,
        TosuScoreJudgements judgements, double od, double rate, bool stable = false, bool scoreV2 = false)
    {
        var judged = JudgePresses(map, inputs, od, rate, stable);
        var counts = new int[6];
        var offsets = new double?[judged.Length];
        var points = ImmutableArray.CreateBuilder<PlayAccuracyPoint>();
        var sampleStep = Math.Max(1, judged.Length / 180);
        double running = 0;
        for (var index = 0; index < judged.Length; index++)
        {
            var hit = judged[index];
            var (band, value) = hit.Judgement switch
            {
                ReplayJudgement.Perfect => (0, 305),
                ReplayJudgement.Great => (1, 300),
                ReplayJudgement.Good => (2, 200),
                ReplayJudgement.Ok => (3, 100),
                ReplayJudgement.Meh => (4, 50),
                _ => (5, 0)
            };
            var maximum = stable && !scoreV2 ? 300 : 305;
            if (band == 0)
            {
                value = maximum;
            }

            counts[band]++;
            offsets[index] = hit.IsHit ? hit.OffsetMs / rate : null;
            running += value;
            if (index % sampleStep == 0 || index == judged.Length - 1)
            {
                points.Add(new(Math.Max(0, hit.ExpectedMapTimeMs), running / (maximum * (index + 1d))));
            }
        }

        return counts.SequenceEqual(judgements.ToArray()) ? new(offsets, points.ToImmutable()) : null;
    }

    internal static ImmutableArray<JudgedHitEvent> JudgePresses(OsuManiaBeatmap map, IReadOnlyList<ReplayInputEvent> inputs,
        double od, double rate, bool stable)
    {
        int Window(double value) => (int)Math.Floor(value * rate);
        var max = stable ? 16 : od <= 5 ? 22.4 - 0.6 * od : 19.4 - 1.1 * (od - 5);
        var meh = Window(151 - 3 * od);
        return ReplayJudge.JudgeRice(map, inputs, new ReplayJudgeOptions
        {
            Windows = new(Window(max), Window(64 - 3 * od), Window(97 - 3 * od), Window(127 - 3 * od), meh, meh)
        }).JudgedHits;
    }

    internal static double? ChartOd(string raw) =>
        double.TryParse(OverallDifficulty().Match(raw).Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var od)
            ? od : null;

    [GeneratedRegex(@"^OverallDifficulty\s*:\s*([\d.]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex OverallDifficulty();

    [GeneratedRegex(@"^Mode\s*:\s*3\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ManiaMode();
}

internal sealed record ReplayTiming(double?[] Offsets, ImmutableArray<PlayAccuracyPoint> Accuracy);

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
    OsuSubmittedScoreClient osu, LazerLocalReplays localReplays, ManiaTrackerChartRatings charts, PlayMsdHistory history,
    Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate)
{
    private readonly HashSet<long> _seen = [];

    public async Task<string> RateAsync(LazerCompletedPlay play, Action<string> report, CancellationToken cancellationToken)
    {
        var score = await osu.FindAsync(play, _seen, cancellationToken).ConfigureAwait(false);
        if (score is null)
        {
            return "tracker.score_not_found";
        }

        report("tracker.score_calculating");
        var map = play.Map;
        var bytes = await osu.GetBeatmapAsync(map.OnlineId, cancellationToken).ConfigureAwait(false);
        var checksum = OsuSubmittedScoreClient.BeatmapChecksum(bytes);
        if (!OsuSubmittedScoreClient.MatchesBeatmapHash(checksum, map.BeatmapHash) ||
            !OsuSubmittedScoreClient.MatchesBeatmapHash(checksum, score.BeatmapHash))
        {
            AppLogger.Warning("Matching lazer score and beatmap", $"osu! returned a different revision for chart {map.OnlineId}.");
            return "tracker.score_map_changed";
        }

        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if (!ManiaMode().IsMatch(raw))
        {
            return "tracker.score_unrated";
        }

        var parsed = OsuBeatmapParser.Parse(raw, map.Beatmap.Id);
        var match = OverallDifficulty().Match(raw);
        var od = double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedOd)
            ? parsedOd : map.Beatmap.OverallDifficulty;
        var holdRatio = parsed.HitObjects.Count(item => item.IsLongNote) / (double)Math.Max(1, parsed.HitObjects.Length);
        var timing = await TryReadReplayAsync(play, score, checksum, parsed, od, cancellationToken).ConfigureAwait(false);
        var msd = await calculate(new(raw, score.Accuracy, score.Judgements.ToArray(), score.Mods,
            parsed.KeyCount, holdRatio, od, score.Rate, timing?.Offsets), cancellationToken).ConfigureAwait(false);
        if (msd is null)
        {
            return "tracker.score_unrated";
        }

        var chart = await charts.GetChartAsync(map.OnlineId, score.Rate, cancellationToken).ConfigureAwait(false);
        var result = new AnalysisSnapshot
        {
            Beatmap = map.Beatmap with { OverallDifficulty = od },
            Ranks = chart.Rating?.Ranks ?? [],
            Skills = chart.Rating?.Skills ?? [],
            Difficulty = new()
            {
                Keys = parsed.KeyCount,
                LnPercent = holdRatio * 100,
                PerformanceMsd = msd.Msd,
                PerformanceAccuracy = score.Accuracy,
                PerformanceRate = score.Rate,
                PerformanceProvider = msd.UsedReplay ? "MinaCalc · replay" : "MinaCalc · estimate"
            }
        };
        var scoringInput = new TosuBeatmapSnapshot(new BeatmapIdentity(map.Beatmap.Id, map.BeatmapHash, map.Beatmap.SetId),
            raw, new TosuBeatmapMetadata { OverallDifficulty = od }, score.Rate, [.. score.Mods], score.EndedAt)
        {
            FinalJudgements = score.Judgements,
            FinalAccuracy = score.Accuracy,
            FinalClient = "lazer",
            FinalAccuracyTimeline = timing?.Accuracy ?? []
        };
        var (_, status) = await history.ApplyResultAsync(scoringInput, result, cancellationToken).ConfigureAwait(false);
        if (status == PlaySaveStatus.WriteFailed)
        {
            return "tracker.score_not_saved";
        }
        _seen.Add(score.Id);
        if (status != PlaySaveStatus.Stored)
        {
            return status == PlaySaveStatus.Superseded ? "tracker.score_superseded" : "tracker.score_unrated";
        }
        AppLogger.Info("Rated submitted lazer score", $"Score {score.Id}, beatmap {map.OnlineId}, replay timings={timing is not null}.");
        return "tracker.score_saved";
    }

    private async Task<ReplayTiming?> TryReadReplayAsync(LazerCompletedPlay play, OsuSubmittedScore score, string checksum,
        OsuManiaBeatmap parsed, double? od, CancellationToken cancellationToken)
    {
        if (parsed.KeyCount != 4 || parsed.HasLongNotes || score.Mods.Contains("MR") || od is not (>= 0 and <= 10))
        {
            AppLogger.Debug("Rating an osu!lazer replay", $"Score {score.Id}: exact timing is supported for 4K rice without Mirror, at OD 0–10.");
            return null;
        }

        await foreach (var local in localReplays.ReadCandidatesAsync(checksum, play.StartedAt, score.EndedAt, cancellationToken)
            .ConfigureAwait(false))
        {
            if (RecoverRiceTiming(parsed, local.InputEvents, score.Judgements, od.Value, score.Rate) is { } timing)
            {
                AppLogger.Debug("Rating an osu!lazer replay", $"Score {score.Id}: timings recovered from local storage.");
                return timing;
            }
        }

        try
        {
            var data = await osu.GetReplayAsync(score.Id, cancellationToken).ConfigureAwait(false);
            if (data is null)
            {
                AppLogger.Debug("Reading submitted lazer replay", $"Replay for score {score.Id} is unavailable. API reported has_replay={score.HasReplay}.");
                return null;
            }

            var replay = LazerReplayDecoder.Read(data);
            if (!replay.Metadata.BeatmapHash.Equals(checksum, StringComparison.OrdinalIgnoreCase))
            {
                AppLogger.Debug("Reading submitted lazer replay", $"Replay for score {score.Id} belongs to another chart revision.");
                return null;
            }

            var timing = RecoverRiceTiming(parsed, replay.InputEvents, score.Judgements, od.Value, score.Rate);
            if (timing is null)
            {
                AppLogger.Debug("Rating an osu!lazer replay", $"Replay judgements did not match score {score.Id}.");
            }
            return timing;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or ReplayAnalysisException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Debug("Reading submitted lazer replay", exception.Message);
            return null;
        }
    }

    internal static ReplayTiming? RecoverRiceTiming(OsuManiaBeatmap map, IReadOnlyList<ReplayInputEvent> inputs,
        TosuScoreJudgements judgements, double od, double rate)
    {
        int Window(double value) => (int)Math.Floor(value * rate);
        var max = od <= 5 ? 22.4 - 0.6 * od : 19.4 - 1.1 * (od - 5);
        var meh = Window(151 - 3 * od);
        var judged = ReplayJudge.JudgeRice(map, inputs, new ReplayJudgeOptions
        {
            Windows = new(Window(max), Window(64 - 3 * od), Window(97 - 3 * od), Window(127 - 3 * od), meh, meh)
        }).JudgedHits;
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
            counts[band]++;
            offsets[index] = hit.IsHit ? hit.OffsetMs / rate : null;
            running += value;
            if (index % sampleStep == 0 || index == judged.Length - 1)
            {
                points.Add(new(Math.Max(0, hit.ExpectedMapTimeMs), running / (305 * (index + 1d))));
            }
        }

        return counts.SequenceEqual(judgements.ToArray()) ? new(offsets, points.ToImmutable()) : null;
    }

    [GeneratedRegex(@"^OverallDifficulty\s*:\s*([\d.]+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex OverallDifficulty();

    [GeneratedRegex(@"^Mode\s*:\s*3\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ManiaMode();
}

internal sealed record ReplayTiming(double?[] Offsets, ImmutableArray<PlayAccuracyPoint> Accuracy);

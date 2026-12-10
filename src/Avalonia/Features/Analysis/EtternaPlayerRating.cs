using ManiaMapAnalyzerOverlay.Avalonia.Models;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class EtternaPlayerRating
{
    internal static readonly string[] SkillNames = ["Stream", "Jumpstream", "Handstream", "Stamina", "JackSpeed", "Chordjack", "Technical"];

    internal static IReadOnlyList<DailyRating> BuildHistory(IEnumerable<Play> plays, string version, TimeZoneInfo zone)
    {
        var days = plays.OrderBy(p => p.CapturedAt).ThenBy(p => p.Replay?.Id)
            .GroupBy(p => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(p.CapturedAt, zone).Date));
        var best = new Dictionary<string, Dictionary<float, Play>>(StringComparer.OrdinalIgnoreCase);
        var history = new List<DailyRating>();
        RatingProfile? profile = null;
        foreach (var day in days)
        {
            var changed = false;
            foreach (var play in day)
            {
                changed |= UpdateBest(best, play, version);
            }
            if (changed)
            {
                profile = Summarize(best);
            }

            if (profile is not null)
            {
                history.Add(new(day.Key, profile));
            }
        }
        return history;
    }

    internal static RatingProfile? Current(IEnumerable<Play> plays, string version)
    {
        var best = new Dictionary<string, Dictionary<float, Play>>(StringComparer.OrdinalIgnoreCase);
        foreach (var play in plays)
        {
            UpdateBest(best, play, version);
        }

        return best.Count == 0 ? null : Summarize(best);
    }

    private static bool UpdateBest(Dictionary<string, Dictionary<float, Play>> best, Play play, string version)
    {
        if (play.Keys != 4 || play.Passed != true || play.Replay is not { } replay || replay.Calculator != version ||
            play.Profile is not { IsValid: true } score)
        {
            return false;
        }

        var chart = LocalProgressReport.ChartKey(play);
        if (!best.TryGetValue(chart, out var rates))
        {
            rates = [];
            best.Add(chart, rates);
        }
        var rate = MathF.Round((float)play.Rate * 10000f, MidpointRounding.AwayFromZero);
        if (rates.TryGetValue(rate, out var previous) && (previous.Profile!.Wife > score.Wife ||
            previous.Profile.Wife == score.Wife && (previous.CapturedAt < play.CapturedAt ||
            previous.CapturedAt == play.CapturedAt && previous.Replay!.Id.CompareTo(replay.Id) <= 0)))
        {
            return false;
        }

        rates[rate] = play;
        return true;
    }

    private static RatingProfile Summarize(Dictionary<string, Dictionary<float, Play>> best)
    {
        var selected = best.Values.SelectMany(rates => rates.Values.OrderByDescending(p => p.Profile!.Overall)
            .ThenBy(p => p.Rate).Take(2)).Select(p => p.Profile!).ToArray();
        var skills = Enumerable.Range(0, EtternaScoreSsr.SkillCount)
            .Select(i => AggregateSkill(selected.Select(p => (float)p.Skills[i]).Order().ToArray())).ToArray();
        return new(skills.Average(), skills, best.Count);
    }

    // Etterna v0.75.1, ScoreManager::CalcPlayerRating and MinaCalcHelpers::aggregate_skill.
    internal static float AggregateSkill(float[] scores)
    {
        var rating = 0f;
        var step = 10.24f;
        for (var pass = 0; pass < 11; pass++)
        {
            double contribution;
            do
            {
                rating += step;
                contribution = 0;
                foreach (var score in scores)
                {
                    if (score > rating)
                    {
                        contribution += 2 / ErfcPositive(0.1 * (score - rating)) - 2;
                    }
                }
                if (rating >= 100 && contribution > Math.Pow(2, rating * 0.1))
                {
                    return 100;
                }
            } while (Math.Pow(2, rating * 0.1) < contribution);
            rating -= step;
            step /= 2;
        }
        return Math.Clamp((rating + 2 * step) * 1.05f, 0, 100);
    }

    // Abramowitz & Stegun 7.1.26, evaluated as erfc for positive arguments.
    private static double ErfcPositive(double x)
    {
        var t = 1 / (1 + 0.3275911 * x);
        var poly = ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t;
        return poly * Math.Exp(-x * x);
    }
}

internal sealed record RatingProfile(double Overall, float[] Skills, int Charts);
internal sealed record DailyRating(DateOnly Date, RatingProfile Profile);

using System;
using System.Globalization;
using System.Linq;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class PlayDanRating
{
    // Mania Tracker's published per-play credit curves (MIT).
    // https://github.com/aleju03/mania-hub/blob/main/algorithms/player/dan-credit.ts
    private static readonly (double At, double Value)[] _bonus = [(0, 0), (0.25, 0), (0.675, 0.2), (0.75, 0.7), (0.875, 1.1), (1, 1.5)];
    private static readonly (double At, double Value)[] _penalty = [(0, 0), (0.2, -0.5075), (0.8, -1.25), (1, -1.5)];
    private static readonly (double At, double Value)[] _lnPenalty = [(0, 0), (1d / 3, -1.25), (2d / 3, -1.5), (1, -1.75)];
    private static readonly (double At, double Value)[] _fourKeyLnBonus = [(0, 0), (0.01, 0), (0.015, 0.15), (0.02, 0.3), (0.025, 0.5), (0.027, 0.7)];
    private static readonly (double At, double Value)[] _fourKeyLnPenalty = [(0, 0), (1d / 6, -0.5075), (4d / 6, -1.25), (5d / 6, -1.5), (1, -1.75)];
    private static readonly (double At, double Value)[] _sevenKeyAccuracy =
        [(0.96, 0.96), (0.965, 0.973), (0.97, 0.9782), (0.975, 0.9829), (0.98, 0.988), (0.985, 0.9919), (0.99, 0.995), (0.995, 0.9984), (1, 1)];

    private static readonly string[] _reformNames = ["Alpha", "Beta", "Gamma", "Delta", "Epsilon", "Emik Zeta", "Thaumiel Eta", "CloverWisp Theta", "Iota", "Kappa"];
    private static readonly string[] _fourKeyLnNames = ["Yoake", "Yuugure", "Yoru", "Yami", "Yume", "Yokaze", "Yeehee"];
    private static readonly string[] _sixKeyNames = ["Terra", "Celestial", "Mystery", "Nihility", "Finish"];
    private static readonly string[] _sevenKeyNames = ["Gamma", "Azimuth", "Zenith", "Stellium"];
    private static readonly (string Suffix, double Offset)[] _tierOffsets =
        [(" mid/high", 0.2), (" mid/low", -0.2), (" high", 0.4), (" low", -0.4), (" mid", 0), ("++", 0.4), ("--", -0.4), ("+", 0.2), ("-", -0.2)];

    public static RankEstimate? Estimate(TosuBeatmapSnapshot beatmap, AnalysisSnapshot analysis)
    {
        var keys = analysis.Difficulty.Keys;
        var chartRank = analysis.Ranks.FirstOrDefault(rank => rank.IsPrimary);
        if (analysis.Difficulty.Vibro is not null || beatmap.EtternaDifficulty is not null && beatmap.FinalClient != "etterna-local" || beatmap.FinalAccuracy is not double accuracy || accuracy is <= 0 or > 1 ||
            beatmap.Mods.Contains("EZ") || keys is not (4 or 6 or 7) || chartRank?.SystemId is not ("rc-dan" or "ln-dan"))
        {
            return null;
        }

        var ln = chartRank.SystemId == "ln-dan";
        var mode = keys.Value;
        var fourKeyLn = mode == 4 && ln;
        var minimumOd = fourKeyLn ? 7 : mode == 7 && ln ? 5 : 5.5;
        if (analysis.Beatmap.OverallDifficulty is double od && od < minimumOd)
        {
            return null;
        }

        var (names, firstNamed) = Ladder(mode, ln);
        var chartDan = chartRank.NumericValue ?? ParseLevel(chartRank.Value, names, firstNamed);
        if (chartDan is not double level || !double.IsFinite(level))
        {
            return null;
        }

        var bar = fourKeyLn ? 0.97 : ln || mode != 4 && level < 1 ? 0.95 : 0.96;
        if (beatmap.FinalJudgements is { Total: > 0 } counts)
        {
            var max = fourKeyLn ? 305 : 300;
            accuracy = (max * (double)counts.Perfect + 300d * counts.Great + 200d * counts.Good +
                100d * counts.Ok + 50d * counts.Meh) / (max * (double)counts.Total);
        }
        else if (fourKeyLn && beatmap.FinalClient != "lazer" && !beatmap.Mods.Contains("SV2") && !beatmap.Mods.Contains("V2"))
        {
            bar += 0.005;
        }

        var delta = accuracy - bar;
        var window = fourKeyLn ? 0.06 : ln ? 0.03 : 0.05;
        if (delta < -window - 1e-9)
        {
            return null;
        }

        double offset;
        if (delta < 0)
        {
            offset = Interpolate(fourKeyLn ? _fourKeyLnPenalty : ln ? _lnPenalty : _penalty, -delta / window);
        }
        else if (fourKeyLn)
        {
            offset = Interpolate(_fourKeyLnBonus, delta);
        }
        else
        {
            if (mode == 7 && !ln && accuracy >= 0.96)
            {
                delta = Interpolate(_sevenKeyAccuracy, accuracy) - bar;
            }

            offset = Interpolate(_bonus, delta / Math.Max(1 - bar, 0.04));
            var dominant = analysis.Skills.Where(skill => skill.Id != "skills.overall")
                .MaxBy(skill => skill.Value)?.Id;
            if (mode == 4 && !ln && dominant is "skills.jackspeed" or "skills.chordjack")
            {
                offset *= 0.5;
            }
        }

        var top = mode == 6 && !ln ? 9 : firstNamed + names.Length - 1;
        var intro = mode == 4 && !ln;
        var credited = Math.Clamp(level + offset, intro ? -2.4 : fourKeyLn ? 0.5 : -0.5, top + 0.4);
        var baseLevel = Math.Clamp((int)Math.Floor(credited + 0.5), intro ? -2 : 0, top);
        var tier = Math.Clamp((int)Math.Round((credited - baseLevel) / 0.2, MidpointRounding.AwayFromZero), -2, 2);
        var suffix = tier switch
        {
            -2 => "--",
            -1 => "-",
            1 => "+",
            2 => "++",
            _ => ""
        };
        var label = baseLevel >= firstNamed ? names[baseLevel - firstNamed] :
            intro && baseLevel <= 0 ? $"Intro {baseLevel + 3}" :
            $"{(ln ? "LN" : intro ? "Reform" : "Regular")} {baseLevel}";

        return new RankEstimate
        {
            SystemId = chartRank.SystemId,
            NumericValue = Math.Round(credited, 2),
            Value = label + suffix
        };
    }

    internal static double? ChartLevel(string? label, int mode, bool ln)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }
        var (names, firstNamed) = Ladder(mode, ln);
        return ParseLevel(label, names, firstNamed);
    }

    private static (string[] Names, int FirstNamed) Ladder(int mode, bool ln) => (mode, ln) switch
    {
        (4, false) => (_reformNames, 11),
        (4, true) => (_fourKeyLnNames, 11),
        (6, _) => (_sixKeyNames, 10),
        _ => (_sevenKeyNames, 11)
    };

    private static double? ParseLevel(string label, string[] names, int firstNamed)
    {
        var boundary = label.StartsWith("< ", StringComparison.Ordinal) ? -0.5 : label.StartsWith("> ", StringComparison.Ordinal) ? 0.5 : 0;
        var text = boundary == 0 ? label : label[2..];
        var offset = 0d;
        foreach (var tier in _tierOffsets)
        {
            if (text.EndsWith(tier.Suffix, StringComparison.OrdinalIgnoreCase))
            {
                offset = tier.Offset;
                text = text[..^tier.Suffix.Length];
                break;
            }
        }

        var baseLabel = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (int.TryParse(baseLabel, NumberStyles.None, CultureInfo.InvariantCulture, out var level))
        {
            return level - (text.StartsWith("Intro ", StringComparison.OrdinalIgnoreCase) ? 3 : 0) + (boundary == 0 ? offset : boundary);
        }

        var name = Array.FindIndex(names, name => text.EndsWith(name, StringComparison.OrdinalIgnoreCase));
        return name < 0 ? null : firstNamed + name + (boundary == 0 ? offset : boundary);
    }

    private static double Interpolate((double At, double Value)[] points, double at)
    {
        for (var index = 1; index < points.Length; index++)
        {
            var (upper, next) = points[index];
            if (at <= upper)
            {
                var (lower, previous) = points[index - 1];
                return previous + (next - previous) * Math.Clamp((at - lower) / (upper - lower), 0, 1);
            }
        }

        return points[^1].Value;
    }
}

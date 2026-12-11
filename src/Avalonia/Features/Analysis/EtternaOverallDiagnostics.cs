using System.Globalization;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

// This comparison deliberately stays outside the player rating and practice pipelines.
internal static class EtternaOverallDiagnostics
{
    private const int BestCount = 6;
    private const double LocalScale = 1.05;
    private const double TrackerScale = 1.04;
    private const string LnAxis = "pattern:ln";
    private static readonly double[] _localControl = [21.39, 21.74, 19.93, 22.31, 14.87, 19.64, 22.39];
    private static readonly double[] _trackerControl = [21.05, 21.54, 19.75, 22.10, 14.74, 18.96, 22.18];

    internal static double? BestSix4K(IReadOnlyDictionary<string, double> ratings)
    {
        var regular = EtternaPlayerRating.SkillNames
            .Select(skill => ratings.GetValueOrDefault(skill))
            .Where(HasRating)
            .OrderDescending()
            .Take(BestCount)
            .ToArray();
        if (regular.Length == 0)
        {
            return null;
        }

        var baseline = regular.Average();
        var ln = ratings.GetValueOrDefault(LnAxis);
        if (!HasRating(ln))
        {
            return baseline;
        }

        var withLn = regular.Append(ln).OrderDescending().Take(BestCount).Average();
        // A sparse snapshot can have fewer than six rice values. A weak LN
        // measurement should not pull the comparison down in this case either.
        return Math.Max(baseline, withLn);
    }

    internal static void WriteControlComparison(TextWriter output)
    {
        output.WriteLine("4K control. Formula-only comparison on the supplied rounded axes.");
        Write("Local mean of seven (Etterna Overall)", _localControl.Average());
        Write("Local best six, no LN", BestSix4K(Ratings(_localControl))!.Value);
        Write("Tracker mean of seven, no LN", _trackerControl.Average());
        Write("Tracker best six, no LN", BestSix4K(Ratings(_trackerControl))!.Value);
        Write("Tracker best six, with independent LN 19.98", BestSix4K(Ratings(_trackerControl, 19.98))!.Value);
        output.WriteLine();
        output.WriteLine("Scale-only comparison. The source axes are held fixed before the multiplier.");
        Write("Local mean of seven, 1.05 -> 1.04", _localControl.Average() * TrackerScale / LocalScale);
        Write("Local best six, 1.05 -> 1.04", BestSix4K(Ratings(_localControl))!.Value * TrackerScale / LocalScale);
        Write("Tracker mean of seven, 1.04 -> 1.05", _trackerControl.Average() * LocalScale / TrackerScale);
        Write("Tracker best six, 1.04 -> 1.05", BestSix4K(Ratings(_trackerControl))!.Value * LocalScale / TrackerScale);
        output.WriteLine();
        output.WriteLine("Observed local minus Tracker difference on the displayed axes.");
        Write("Stream", _localControl[0] - _trackerControl[0]);
        Write("Chordjack", _localControl[5] - _trackerControl[5]);
        output.WriteLine("The comparison uses no server-side pool, calibration, or LN model.");

        void Write(string label, double value) => output.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"{label}: {value:F4}"));
    }

    private static Dictionary<string, double> Ratings(double[] regular, double? ln = null)
    {
        var ratings = EtternaPlayerRating.SkillNames.Zip(regular).ToDictionary(pair => pair.First, pair => pair.Second);
        if (ln.HasValue)
        {
            ratings.Add(LnAxis, ln.Value);
        }
        return ratings;
    }

    private static bool HasRating(double value) => double.IsFinite(value) && value >= 1;
}

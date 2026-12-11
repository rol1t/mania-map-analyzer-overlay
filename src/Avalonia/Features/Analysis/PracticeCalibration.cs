namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal enum CalibrationFeature
{
    None, Length, Holds, ScrollVelocity, Rate, SecondarySkill, StrongChartMedian
}

internal readonly record struct PracticeCalibrationFeatures(string Family, AttemptVariant Variant, double Margin, string Skill,
    double? LengthSeconds = null, double? HoldRatio = null, string? ScrollVelocity = null,
    double? SecondaryMargin = null, double? StrongChartMedianMargin = null)
{
    internal int Band => Margin >= 1 ? 2 : Margin >= -2 ? 1 : 0;

    internal int? Value(CalibrationFeature feature) => feature switch
    {
        CalibrationFeature.Length when LengthSeconds is double seconds => seconds < 90 ? 0 : seconds < 210 ? 1 : 2,
        CalibrationFeature.Holds when HoldRatio is double holds => holds < .05 ? 0 : holds < .45 ? 1 : 2,
        CalibrationFeature.ScrollVelocity => ScrollVelocity switch { "none" => 0, "light" => 1, "hard" or "memory-like" => 2, _ => null },
        CalibrationFeature.Rate => Variant.Conditions.RateTicks < 10000 ? 0 : Variant.Conditions.RateTicks == 10000 ? 1 : 2,
        CalibrationFeature.SecondarySkill when SecondaryMargin is double margin => MarginBand(margin),
        CalibrationFeature.StrongChartMedian when StrongChartMedianMargin is double margin => MarginBand(margin),
        _ => null
    };

    private static int MarginBand(double margin) => margin < -1 ? 0 : margin <= 1 ? 1 : 2;
}

internal sealed record PracticeCalibrationObservation(Guid Id, DateTimeOffset At, PracticeCalibrationFeatures Features,
    bool? Passed, double? StableAccuracy, bool WasSeenBefore = false)
{
    internal double? ComparableAccuracy => Passed == true && StableAccuracy is >= 0 and <= 1 ? StableAccuracy : null;
    internal bool? Cleared => Passed == false ? false : ComparableAccuracy is { } accuracy ? accuracy >= .96 : null;
}

internal readonly record struct PracticeCalibrationEvidence(int Attempts, int Charts, int Failed, int FailedCharts, int KnownPassedScores);
internal sealed record PracticeProbability(double Pass, double Clear, double StableAccuracy, PracticeCalibrationEvidence Evidence);

internal sealed class PracticeCalibration
{
    internal const string ModelVersion = "practice-calibration-1";
    internal static readonly CalibrationFeature[] FeaturesToEvaluate = Enum.GetValues<CalibrationFeature>()[1..];
    private readonly Dictionary<string, Cohort> _cohorts = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _seen = [];
    private readonly HashSet<string> _seenFamilies = new(StringComparer.Ordinal);
    private readonly HashSet<(string Client, bool Repeat)> _validated = [];
    private DateTimeOffset _latest;

    internal void Validate(string client, bool repeat) => _validated.Add((client, repeat));

    internal PracticeCalibrationEvidence Evidence(PracticeCalibrationFeatures features) =>
        _cohorts.TryGetValue(features.Variant.Conditions.Client, out var cohort) ? cohort.Evidence : default;

    internal bool IsRepeat(PracticeCalibrationFeatures features) => _seenFamilies.Contains(features.Family);

    internal void IncludeArchiveFamilies(IEnumerable<string> families) => _seenFamilies.UnionWith(families);

    internal PracticeProbability? Predict(PracticeCalibrationFeatures features, DateTimeOffset? at = null)
    {
        var client = features.Variant.Conditions.Client;
        return _validated.Contains((client, IsRepeat(features))) ? Evaluate(features, at ?? DateTimeOffset.UtcNow) : null;
    }

    internal PracticeProbability? Evaluate(PracticeCalibrationFeatures features, DateTimeOffset at,
        bool baseline = false, CalibrationFeature extension = CalibrationFeature.None)
    {
        if (at < _latest || !_cohorts.TryGetValue(features.Variant.Conditions.Client, out var cohort))
        {
            return null;
        }

        var evidence = cohort.Evidence;
        var overall = cohort.Overall.At(at);
        if (evidence is not { Attempts: >= 40, Failed: >= 5, FailedCharts: >= 3, KnownPassedScores: >= 15 } ||
            cohort.Families.Count < 12 ||
            overall is not { Attempts: >= 12, KnownScores: >= 5, Clears: > 0, Passes: > 0 } ||
            overall.Attempts - overall.Passes < 2 || overall.KnownScores - overall.Clears < 2)
        {
            return null;
        }

        // Smooth pass and clear given a known successful score separately. A failed
        // attempt is a known non-clear, while an unconverted pass supplies no accuracy.
        var rates = new Rates((overall.Passes + 1) / (overall.Attempts + 2),
            (overall.Clears + 1) / (overall.KnownScores + 2), overall.Accuracy / overall.KnownScores);
        if (!baseline)
        {
            var band = features.Band;
            var skill = (band, features.Skill);
            rates = rates.Blend(cohort.Bands.GetValueOrDefault(band)?.At(at) ?? default, 12);
            rates = rates.Blend(cohort.Skills.GetValueOrDefault(skill)?.At(at) ?? default, 16);
            if (features.Value(extension) is int value)
            {
                rates = rates.Blend(cohort.Extensions.GetValueOrDefault((extension, band, features.Skill, value))?.At(at) ?? default, 20);
            }
            rates = rates.Blend(cohort.Variants.GetValueOrDefault(features.Variant)?.At(at) ?? default, 5);
        }

        return new(rates.Pass, rates.Pass * rates.ConditionalClear, rates.Accuracy, evidence);
    }

    internal void Add(PracticeCalibrationObservation observation, bool measureExtensions)
    {
        if (observation.At < _latest || !_seen.Add(observation.Id))
        {
            return;
        }
        _latest = observation.At;
        var features = observation.Features;
        var client = features.Variant.Conditions.Client;
        var cohort = GetOrAdd(_cohorts, client);
        _seenFamilies.Add(features.Family);
        if (observation.Passed is not bool passed)
        {
            return;
        }
        // Each family contributes at most three current units to cross-map estimates.
        // A variant has its own cap so one map can inform its own repeat forecast.
        var family = GetOrAdd(cohort.Families, features.Family);
        var variant = GetOrAdd(cohort.Variants, features.Variant);
        var weight = Math.Clamp(3 - family.At(observation.At).Attempts, 0, 1);
        var variantWeight = Math.Clamp(3 - variant.At(observation.At).Attempts, 0, 1);
        var comparable = observation.ComparableAccuracy;
        family.Add(observation.At, passed, comparable, weight);
        variant.Add(observation.At, passed, comparable, variantWeight);
        cohort.Overall.Add(observation.At, passed, comparable, weight);
        cohort.Charts.Add(features.Variant.Revision);
        if (!passed)
        {
            cohort.FailedFamilies.Add(features.Family);
        }
        if (weight == 0)
        {
            return;
        }
        var band = features.Band;
        GetOrAdd(cohort.Bands, band).Add(observation.At, passed, comparable, weight);
        GetOrAdd(cohort.Skills, (band, features.Skill)).Add(observation.At, passed, comparable, weight);
        if (measureExtensions)
        {
            foreach (var extension in FeaturesToEvaluate)
            {
                if (features.Value(extension) is int value)
                {
                    GetOrAdd(cohort.Extensions, (extension, band, features.Skill, value)).Add(observation.At, passed, comparable, weight);
                }
            }
        }
    }

    private static T GetOrAdd<TKey, T>(Dictionary<TKey, T> index, TKey key) where TKey : notnull where T : new()
    {
        if (!index.TryGetValue(key, out var value))
        {
            value = new T();
            index.Add(key, value);
        }
        return value;
    }

    private sealed class Cohort
    {
        internal Tally Overall { get; } = new();
        internal Dictionary<string, Tally> Families { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Charts { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> FailedFamilies { get; } = new(StringComparer.Ordinal);
        internal Dictionary<int, Tally> Bands { get; } = [];
        internal Dictionary<(int Band, string Skill), Tally> Skills { get; } = [];
        internal Dictionary<(CalibrationFeature Feature, int Band, string Skill, int Value), Tally> Extensions { get; } = [];
        internal Dictionary<AttemptVariant, Tally> Variants { get; } = [];
        internal PracticeCalibrationEvidence Evidence => new(Overall.Count, Charts.Count, Overall.Failures, FailedFamilies.Count, Overall.KnownScores);
    }

    private readonly record struct Rates(double Pass, double ConditionalClear, double Accuracy)
    {
        internal Rates Blend(Mass sample, double prior) => new(
            (Pass * prior + sample.Passes) / (prior + sample.Attempts),
            (ConditionalClear * prior + sample.Clears) / (prior + sample.KnownScores),
            (Accuracy * prior + sample.Accuracy) / (prior + sample.KnownScores));
    }

    private readonly record struct Mass(double Attempts, double Passes, double KnownScores, double Clears, double Accuracy)
    {
        internal Mass Scale(double factor) => new(Attempts * factor, Passes * factor, KnownScores * factor, Clears * factor, Accuracy * factor);
    }

    private sealed class Tally
    {
        private DateTimeOffset _at;
        private Mass _mass;
        internal int Count
        {
            get; private set;
        }
        internal int Failures
        {
            get; private set;
        }
        internal int KnownScores
        {
            get; private set;
        }

        internal Mass At(DateTimeOffset at) => at == _at ? _mass : _mass.Scale(Math.Pow(.5, (at - _at).TotalDays / 90));

        internal void Add(DateTimeOffset at, bool passed, double? accuracy, double weight)
        {
            var prior = At(at);
            _at = at;
            _mass = new(prior.Attempts + weight, prior.Passes + (passed ? weight : 0),
                prior.KnownScores + (accuracy.HasValue ? weight : 0), prior.Clears + (accuracy >= .96 ? weight : 0),
                prior.Accuracy + accuracy.GetValueOrDefault() * weight);
            Count++;
            Failures += passed ? 0 : 1;
            KnownScores += accuracy.HasValue ? 1 : 0;
        }
    }
}

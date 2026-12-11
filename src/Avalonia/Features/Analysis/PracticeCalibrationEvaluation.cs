namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record PracticeCalibrationFit(PracticeCalibration Model, PracticeCalibrationReport Report);
internal sealed record PracticeCalibrationReport(int FeatureRows, int Forecasts, double Coverage,
    PracticeCalibrationTier[] TierRates, PracticeCalibrationGroup[] Groups);
internal sealed record PracticeCalibrationTier(string Tier, int Cards, int Families, int Recorded, int KnownPass, int Pass,
    int KnownClear, int Clear, double? PassRate, double? ClearRate, double? ForecastCoverage);
internal sealed record PracticeCalibrationGroup(string Client, bool Repeat, int Cards, int FailedCards, bool Validated,
    PracticeCalibrationMetrics Baseline, PracticeCalibrationMetrics Model, Dictionary<string, PracticeCalibrationAlternative> Alternatives);
internal sealed record PracticeCalibrationAlternative(int RowsWithFeature, PracticeCalibrationMetrics Metrics);
internal sealed record PracticeCalibrationMetrics(PracticeCalibrationBinary Pass, PracticeCalibrationBinary Clear,
    int AccuracySamples, double? MeanAbsoluteErrorPoints);
internal sealed record PracticeCalibrationBinary(int Count, double? Brier, double? CalibrationError, PracticeCalibrationBin[] Bins);
internal sealed record PracticeCalibrationBin(double From, double To, int Count, double? Predicted, double? Observed);

internal static class PracticeCalibrationEvaluation
{
    internal static PracticeCalibrationFit Fit(IEnumerable<PracticeCalibrationObservation> observations, CancellationToken token,
        Action<PracticeCalibrationObservation, PracticeProbability?>? trace = null, bool measureExtensions = true)
    {
        var model = new PracticeCalibration();
        var groups = new Dictionary<(string Client, bool Repeat), Evaluation>();
        var tiers = new Dictionary<int, Tier>();
        var forecasts = 0;
        var rows = observations.DistinctBy(o => o.Id).OrderBy(o => o.At).ThenBy(o => o.Id).ToArray();
        foreach (var cut in rows.GroupBy(row => row.At))
        {
            token.ThrowIfCancellationRequested();
            foreach (var row in cut)
            {
                var prediction = model.Evaluate(row.Features, row.At);
                trace?.Invoke(row, prediction);
                var tier = GetOrAdd(tiers, row.Features.Band);
                tier.Add(row, prediction is not null);
                if (prediction is null)
                {
                    continue;
                }
                forecasts++;
                // A first-family evaluation cut has no training evidence from that family.
                var segment = (row.Features.Variant.Conditions.Client, row.WasSeenBefore || model.IsRepeat(row.Features));
                var group = GetOrAdd(groups, segment);
                var baseline = model.Evaluate(row.Features, row.At, baseline: true)!;
                group.Add(row, prediction, baseline);
                if (measureExtensions)
                {
                    foreach (var feature in PracticeCalibration.FeaturesToEvaluate)
                    {
                        var alternative = model.Evaluate(row.Features, row.At, extension: feature)!;
                        var measurement = GetOrAdd(group.Alternatives, feature);
                        measurement.RowsWithFeature += row.Features.Value(feature).HasValue ? 1 : 0;
                        measurement.Metrics.Add(row, alternative);
                    }
                }
            }
            foreach (var row in cut)
            {
                model.Add(row, measureExtensions);
            }
        }

        var results = new List<PracticeCalibrationGroup>();
        foreach (var (key, group) in groups.OrderBy(x => x.Key.Client, StringComparer.Ordinal).ThenBy(x => x.Key.Repeat))
        {
            var baseline = group.Baseline.Snapshot();
            var scored = group.Model.Snapshot();
            var valid = group.IsValidated(baseline, scored);
            if (valid)
            {
                model.Validate(key.Client, key.Repeat);
            }
            results.Add(new(key.Client, key.Repeat, group.Cards.Count, group.FailedCards.Count, valid, baseline, scored,
                group.Alternatives.ToDictionary(pair => pair.Key.ToString(),
                    pair => new PracticeCalibrationAlternative(pair.Value.RowsWithFeature, pair.Value.Metrics.Snapshot()), StringComparer.Ordinal)));
        }
        return new(model, new(rows.Length, forecasts, rows.Length == 0 ? 0 : (double)forecasts / rows.Length,
            tiers.OrderBy(pair => pair.Key).Select(pair => pair.Value.Snapshot(pair.Key)).ToArray(), results.ToArray()));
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

    private sealed class Tier
    {
        private readonly HashSet<string> _cards = new(StringComparer.Ordinal);
        private readonly HashSet<string> _families = new(StringComparer.Ordinal);
        private int _attempts, _knownPass, _pass, _knownClear, _clear, _covered;

        internal void Add(PracticeCalibrationObservation row, bool covered)
        {
            _cards.Add(row.Features.Variant.Revision);
            _families.Add(row.Features.Family);
            _attempts++;
            _covered += covered ? 1 : 0;
            _knownPass += row.Passed.HasValue ? 1 : 0;
            _pass += row.Passed == true ? 1 : 0;
            _knownClear += row.Cleared.HasValue ? 1 : 0;
            _clear += row.Cleared == true ? 1 : 0;
        }

        internal PracticeCalibrationTier Snapshot(int band) => new(band switch
        {
            2 => "comfortable",
            1 => "challenging",
            _ => "stretch"
        },
            _cards.Count, _families.Count, _attempts, _knownPass, _pass, _knownClear, _clear,
            Ratio(_pass, _knownPass), Ratio(_clear, _knownClear), Ratio(_covered, _attempts));
    }

    private sealed class Evaluation
    {
        internal HashSet<string> Cards { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> FailedCards { get; } = new(StringComparer.Ordinal);
        private readonly HashSet<string> _families = new(StringComparer.Ordinal);
        private readonly HashSet<string> _failedFamilies = new(StringComparer.Ordinal);
        internal Metrics Baseline { get; } = new();
        internal Metrics Model { get; } = new();
        internal Dictionary<CalibrationFeature, Alternative> Alternatives { get; } = [];

        internal void Add(PracticeCalibrationObservation row, PracticeProbability forecast, PracticeProbability baseline)
        {
            if (row.Passed.HasValue)
            {
                Cards.Add(row.Features.Variant.Revision);
                _families.Add(row.Features.Family);
            }
            if (row.Passed == false)
            {
                FailedCards.Add(row.Features.Variant.Revision);
                _failedFamilies.Add(row.Features.Family);
            }
            Baseline.Add(row, baseline);
            Model.Add(row, forecast);
        }

        // These are conservative publication gates, evaluated for each client and
        // first-family/repeat segment. Feature comparisons are diagnostic only.
        internal bool IsValidated(PracticeCalibrationMetrics baseline, PracticeCalibrationMetrics model) =>
            _families.Count >= 20 && _failedFamilies.Count >= 5 && model.Pass.Count >= 80 && model.Clear.Count >= 60 &&
            model.AccuracySamples >= 30 && Model.Successes >= 10 && Model.Clears >= 5 && Model.NonClears >= 10 &&
            model.Pass.Brier <= baseline.Pass.Brier - .002 && model.Clear.Brier <= baseline.Clear.Brier - .002 &&
            model.Pass.CalibrationError <= baseline.Pass.CalibrationError + .02 &&
            model.Clear.CalibrationError <= baseline.Clear.CalibrationError + .02 &&
            model.MeanAbsoluteErrorPoints <= baseline.MeanAbsoluteErrorPoints + .1;
    }

    private sealed class Alternative
    {
        internal int RowsWithFeature;
        internal Metrics Metrics { get; } = new();
    }

    private sealed class Metrics
    {
        private readonly Binary _pass = new();
        private readonly Binary _clear = new();
        private int _accuracies;
        private double _accuracyError;
        internal int Successes => _pass.Positive;
        internal int Clears => _clear.Positive;
        internal int NonClears => _clear.Count - _clear.Positive;

        internal void Add(PracticeCalibrationObservation row, PracticeProbability prediction)
        {
            if (row.Passed is bool passed)
            {
                _pass.Add(prediction.Pass, passed);
            }
            if (row.Cleared is bool cleared)
            {
                _clear.Add(prediction.Clear, cleared);
            }
            if (row.ComparableAccuracy is double accuracy)
            {
                _accuracies++;
                _accuracyError += Math.Abs(prediction.StableAccuracy - accuracy) * 100;
            }
        }

        internal PracticeCalibrationMetrics Snapshot() => new(_pass.Snapshot(), _clear.Snapshot(), _accuracies, Ratio(_accuracyError, _accuracies));
    }

    private sealed class Binary
    {
        private readonly (int Count, double Predicted, int Observed)[] _bins = new (int, double, int)[5];
        private double _loss;
        internal int Count
        {
            get; private set;
        }
        internal int Positive
        {
            get; private set;
        }
        internal void Add(double prediction, bool outcome)
        {
            var actual = outcome ? 1 : 0;
            var difference = prediction - actual;
            _loss += difference * difference;
            Count++;
            Positive += actual;
            var index = Math.Min((int)(prediction * _bins.Length), _bins.Length - 1);
            var prior = _bins[index];
            _bins[index] = (prior.Count + 1, prior.Predicted + prediction, prior.Observed + actual);
        }

        internal PracticeCalibrationBinary Snapshot() => new(Count, Ratio(_loss, Count),
            Ratio(_bins.Sum(bin => Math.Abs(bin.Predicted - bin.Observed)), Count),
            _bins.Select((bin, i) => new PracticeCalibrationBin((double)i / _bins.Length, (double)(i + 1) / _bins.Length,
                bin.Count, Ratio(bin.Predicted, bin.Count), Ratio(bin.Observed, bin.Count))).ToArray());
    }

    private static double? Ratio(double numerator, int denominator) => denominator == 0 ? null : numerator / denominator;
}

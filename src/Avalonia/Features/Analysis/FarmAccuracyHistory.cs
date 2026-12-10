using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class FarmAccuracyHistory
{
    private const decimal MinimumPercent = 80.01m;
    private const decimal MaximumPercent = 99.5m;
    private const decimal BaselinePercent = 97;
    private const double PointsPerMsd = .75;
    private readonly Dictionary<string, Dictionary<double, decimal>> _best = new(StringComparer.OrdinalIgnoreCase);

    internal FarmAccuracyHistory(IEnumerable<Play> plays)
    {
        foreach (var play in plays)
        {
            if (play.Passed != true || play.Replay is not { } replay || !LocalLibrary.OsuMania.Includes(replay.Source) ||
                string.IsNullOrWhiteSpace(replay.ChartHash) || replay.HasVibroTitle || play.IsVibro == true ||
                play.Rate is not (1 or .75 or 1.5) || play.Judgements is not { Total: > 0 } hits ||
                !LazerBeatmapFeed.SupportsMods(replay.Mods?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? []))
            {
                continue;
            }

            var accuracy = WeightedAccuracy(hits);
            if (!_best.TryGetValue(replay.ChartHash, out var rates))
            {
                rates = [];
                _best[replay.ChartHash] = rates;
            }
            rates[play.Rate] = Math.Max(accuracy, rates.GetValueOrDefault(play.Rate));
        }
    }

    private static decimal WeightedAccuracy(TosuScoreJudgements hits) =>
        (320m * hits.Perfect + 300m * hits.Great + 200m * hits.Good + 100m * hits.Ok + 50m * hits.Meh) / (3.2m * hits.Total);

    private decimal BestAt(InstalledChart chart, double rate) => Math.Max(
        _best.GetValueOrDefault(chart.Hash)?.GetValueOrDefault(rate) ?? 0,
        chart.Md5 is { } md5 ? _best.GetValueOrDefault(md5)?.GetValueOrDefault(rate) ?? 0 : 0);

    // Estimate the chart MSD at which this player can score around 97%.
    // Each distinct chart contributes at most one result. Use the upper quartile
    // to represent a strong attempt without treating one exceptional score as typical.
    internal double? ReferenceMsd(IEnumerable<CatalogChart> catalog, int keys)
    {
        if (_best.Count == 0)
        {
            return null;
        }

        var samples = new List<double>();
        foreach (var entry in catalog)
        {
            if (entry.Chart.Keys != keys || !entry.Chart.AwardsPp || entry.Chart.OnlineId <= 0 ||
                entry.Data.Vibro is not null || entry.Data.Farm is not { Length: > 0 } variants)
            {
                continue;
            }
            if (!_best.ContainsKey(entry.Chart.Hash) && (entry.Chart.Md5 is not { } md5 || !_best.ContainsKey(md5)))
            {
                continue;
            }

            double? strongest = null;
            Add(1, entry.Data.Msd);
            foreach (var variant in variants)
            {
                if (variant.Data.Vibro is null)
                {
                    Add(variant.Rate, variant.Data.Msd);
                }
            }
            if (strongest.HasValue)
            {
                samples.Add(strongest.Value);
            }

            void Add(double rate, double? msd)
            {
                var accuracy = BestAt(entry.Chart, rate);
                if (accuracy >= MinimumPercent && msd is > 0 && double.IsFinite(msd.Value))
                {
                    var reference = msd.Value + (double)(Math.Min(accuracy, MaximumPercent) - BaselinePercent) / PointsPerMsd;
                    strongest = Math.Max(strongest ?? reference, reference);
                }
            }
        }

        if (samples.Count < PracticeAdvisor.MinimumCharts)
        {
            return null;
        }
        samples.Sort();
        return samples[(samples.Count - 1) * 3 / 4];
    }

    internal static decimal Estimate(FarmAccuracyHistory? history, InstalledChart chart, FarmVariant variant, double? referenceMsd, double? skillMargin)
    {
        var margin = referenceMsd is { } reference ? reference - variant.Data.Msd!.Value : skillMargin ?? 0;
        var estimate = (decimal)Math.Clamp((double)BaselinePercent + margin * PointsPerMsd, 80, (double)MaximumPercent);
        var recorded = history?.BestAt(chart, variant.Rate) ?? 0;
        return Math.Min(MaximumPercent, Math.Floor(Math.Max(estimate, recorded) * 100) / 100);
    }
}

using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using Xunit;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class PracticeCalibrationTests
{
    [Fact]
    public void UnknownOutcomesAndUnavailableStableAccuracyUseDifferentDenominators()
    {
        var seed = PracticeCalibrationDiagnostics.Fixture(500);
        var row = seed[^1] with
        {
            WasSeenBefore = true
        };
        var cut = row.At.AddHours(1);
        var passWithNoStable = row with
        {
            Id = Id(800),
            At = cut,
            Passed = true,
            StableAccuracy = null
        };
        var failureWithFragment = row with
        {
            Id = Id(801),
            At = cut,
            Passed = false,
            StableAccuracy = .99
        };
        var unknown = row with
        {
            Id = Id(802),
            At = cut,
            Passed = null,
            StableAccuracy = .97
        };
        var baseline = PracticeCalibrationEvaluation.Fit(seed, CancellationToken.None);
        var expanded = PracticeCalibrationEvaluation.Fit(seed.Concat([passWithNoStable, failureWithFragment, unknown]), CancellationToken.None);
        var group = Assert.Single(expanded.Report.Groups, group => group.Client == row.Features.Variant.Conditions.Client && group.Repeat);
        var old = baseline.Report.Groups.SingleOrDefault(item => item.Client == group.Client && item.Repeat);
        Assert.Equal(2, group.Model.Pass.Count - (old?.Model.Pass.Count ?? 0));
        Assert.Equal(1, group.Model.Clear.Count - (old?.Model.Clear.Count ?? 0));
        Assert.Equal(0, group.Model.AccuracySamples - (old?.Model.AccuracySamples ?? 0));
    }

    [Fact]
    public void WalkingForwardScoresEqualTimeAsOneBatchAndFutureRowsDoNotChangePastPredictions()
    {
        var seed = PracticeCalibrationDiagnostics.Fixture(450);
        var time = seed[^1].At.AddHours(1);
        var features = seed.Last(row => row.Features.Variant.Conditions.Client == "lazer").Features;
        var tiePass = new PracticeCalibrationObservation(Id(600), time, features, true, .99);
        var tieFail = tiePass with
        {
            Id = Id(601),
            Passed = false,
            StableAccuracy = null
        };
        var later = tiePass with
        {
            Id = Id(602),
            At = time.AddHours(1)
        };
        var before = new Dictionary<Guid, PracticeProbability?>();
        var after = new Dictionary<Guid, PracticeProbability?>();
        PracticeCalibrationEvaluation.Fit(seed.Concat([tiePass, tieFail]), CancellationToken.None, (row, prediction) => before.Add(row.Id, prediction));
        PracticeCalibrationEvaluation.Fit(seed.Concat([later, tieFail, tiePass]), CancellationToken.None, (row, prediction) => after.Add(row.Id, prediction));

        Assert.NotNull(before[tiePass.Id]);
        Assert.Equal(before[tiePass.Id], before[tieFail.Id]);
        Assert.All(before, entry => Assert.Equal(entry.Value, after[entry.Key]));
    }

    [Fact]
    public void SparseOrPassOnlyTrainingDoesNotEmitPercentages()
    {
        var seed = PracticeCalibrationDiagnostics.Fixture(1000);
        var sparse = PracticeCalibrationEvaluation.Fit(seed[..20], CancellationToken.None);
        var successOnly = PracticeCalibrationEvaluation.Fit(seed.Select(row => row with { Passed = true, StableAccuracy = .97 }), CancellationToken.None);
        Assert.Null(sparse.Model.Predict(seed[0].Features, seed[^1].At));
        Assert.Equal(0, successOnly.Report.Forecasts);
        Assert.Null(successOnly.Model.Predict(seed[0].Features, seed[^1].At));
    }

    [Fact]
    public void RepeatedImportsAndMassRetriesCannotDominateOtherMaps()
    {
        var fixture = PracticeCalibrationDiagnostics.Fixture(1200);
        var before = PracticeCalibrationEvaluation.Fit(fixture, CancellationToken.None);
        var variant = fixture.First(row => row.Features.Variant.Conditions.Client == "lazer").Features;
        var time = fixture[^1].At;
        var baseline = before.Model.Evaluate(variant, time, baseline: true);
        var repeated = Enumerable.Range(2000, 150).Select(index => new PracticeCalibrationObservation(Id(index), time, variant, true, .99));
        var after = PracticeCalibrationEvaluation.Fit(fixture.Concat(fixture).Concat(repeated), CancellationToken.None);
        var shifted = after.Model.Evaluate(variant, time, baseline: true);
        Assert.NotNull(baseline);
        Assert.NotNull(shifted);
        Assert.Equal(fixture.Length + 150, after.Report.FeatureRows);
        Assert.InRange(Math.Abs(shifted.Pass - baseline.Pass), 0, .015);
        var target = after.Model.Evaluate(variant, time);
        Assert.NotNull(target);
        Assert.InRange(target.Clear, 0, target.Pass);
        Assert.InRange(target.Pass, 0, .999999);
        Assert.InRange(target.StableAccuracy, .90, .99);
    }

    [Fact]
    public void FixedSyntheticFixtureSupportsCoverageAndFeatureComparisons()
    {
        var observations = PracticeCalibrationDiagnostics.Fixture();
        var fit = PracticeCalibrationEvaluation.Fit(observations, CancellationToken.None);
        Assert.InRange(fit.Report.Coverage, .7, 1);
        Assert.Contains(fit.Report.Groups, group => group is { Repeat: false });
        Assert.Contains(fit.Report.Groups, group => group is { Repeat: true });
        Assert.Contains(fit.Report.Groups, group => group.Validated);
        Assert.All(fit.Report.Groups, group =>
        {
            Assert.Equal(6, group.Alternatives.Count);
            Assert.All(group.Alternatives.Values, alternative =>
            {
                Assert.Equal(group.Baseline.Pass.Count, alternative.Metrics.Pass.Count);
                Assert.Equal(group.Baseline.Clear.Count, alternative.Metrics.Clear.Count);
                Assert.Equal(group.Baseline.AccuracySamples, alternative.Metrics.AccuracySamples);
            });
        });
    }

    [Fact]
    public async Task ArchiveFeaturesUseStrictPrefixAndTreatAnotherDifficultyOfTheSongAcrossClientsAsSeen()
    {
        var started = new DateTimeOffset(2024, 5, 1, 0, 0, 0, TimeSpan.Zero);
        Play Row(int id, string title, double ssr, DateTimeOffset at, bool result = true) =>
            new(20, .97, 1, "fixture", at, Passed: result,
                Replay: new(Id(id), id.ToString("X32"), "", "calc", "P", "NM", result, title, 0,
                    Source: id == 1 ? "stable" : "lazer"),
                Keys: 4, Profile: new EtternaScoreSsr(.96, ssr, Enumerable.Repeat(ssr, 7).ToArray()), StableAccuracy: .97);
        var early = new[] { Row(1, "Artist – Song [Easy]", 18, started), Row(2, "A – Two [Easy]", 18, started), Row(3, "B – Three [Easy]", 18, started) };
        var tested = Row(4, "Artist – Song [Hard]", 95, started.AddMinutes(1));
        var tiedFuture = Row(5, "C – Four [Hard]", 95, tested.CapturedAt);
        var next = Row(6, "D – Five [Hard]", 95, started.AddMinutes(2));
        var demands = new PracticeChartData(Enumerable.Repeat(15d, 7).ToArray(), null, 15);
        Task<PracticeChartData?> Read(string _, double __, CancellationToken ___) => Task.FromResult<PracticeChartData?>(demands);
        var before = new Dictionary<Guid, PracticeCalibrationObservation>();
        var after = new Dictionary<Guid, PracticeCalibrationObservation>();
        await PracticeCalibrationArchive.FitAsync(early.Concat([tested]).ToArray(), null, "calc", CancellationToken.None,
            readCached: Read, trace: (row, _) => before.Add(row.Id, row));
        var fit = await PracticeCalibrationArchive.FitAsync(early.Concat([tiedFuture, tested, next]).ToArray(), null, "calc", CancellationToken.None,
            readCached: Read, trace: (row, _) => after.Add(row.Id, row));
        Assert.Equal(before[tested.Replay!.Id].Features, after[tested.Replay.Id].Features);
        Assert.True(after[tested.Replay.Id].WasSeenBefore);
        Assert.True(fit.Model.IsRepeat(after[tested.Replay.Id].Features));
        Assert.Equal(after[tested.Replay.Id].Features.Margin, after[tiedFuture.Replay!.Id].Features.Margin);
    }

    private static Guid Id(int value) => new(value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}

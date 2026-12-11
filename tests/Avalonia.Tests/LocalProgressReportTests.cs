using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LocalProgressReportTests
{
    [Fact]
    public void DailyRatingsOnlyUseScoresAvailableAtTheEndOfThatDay()
    {
        var time = DateTimeOffset.UnixEpoch;
        Play Score(int day, string chart, double value) => new(value, 1, 1, "local", time.AddDays(day), Passed: true,
            Replay: new(Guid.NewGuid(), chart, "", "v", "Me", "NM", true, chart, 10), Keys: 4,
            Profile: new(1, value, Enumerable.Range(0, 7).Select(i => value + i).ToArray()));
        var first = Score(0, "a", 10);
        var next = Score(3, "b", 26);
        var history = EtternaPlayerRating.BuildHistory([next, first, first with { Passed = false, CapturedAt = time.AddDays(2) }], "v", TimeZoneInfo.Utc);
        Assert.Equal(3, history.Count);
        Assert.Equal(EtternaPlayerRating.Current([first], "v")!.Skills, history[0].Profile.Skills);
        Assert.Same(history[0].Profile, history[1].Profile);
        Assert.Equal(EtternaPlayerRating.Current([first, next], "v")!.Skills, history[2].Profile.Skills);
        Assert.True(history[2].Profile.Overall > history[0].Profile.Overall);
    }

    [Theory]
    [InlineData(21, "clearable")]
    [InlineData(20, "passable")]
    [InlineData(18, "passable")]
    [InlineData(17.9, "dont-even-try")]
    public void ForecastUsesLimitingRelevantAxisAndRequiresEnoughDistinctCharts(float ability, string tier)
    {
        var profile = new RatingProfile(24, [2, 25, 25, ability, 22, 22, 22], 3);
        double[] demands = [5, 17, 19, 20, 10, 9, 8];
        var forecast = PracticeAdvisor.Estimate(profile, demands);
        Assert.Equal(tier, forecast!.Tier);
        Assert.Equal("Stamina", forecast.Skill);
        Assert.Null(PracticeAdvisor.Estimate(profile with
        {
            Charts = 2
        }, demands));
        Assert.Null(PracticeAdvisor.Estimate(profile, null));
    }

    [Fact]
    public void GroupsByLocalDayChartPlayerAndKeysAndKeepsFailedAttemptsOutOfRating()
    {
        var start = new DateTimeOffset(2026, 12, 8, 19, 45, 0, TimeSpan.Zero);
        Play Attempt(string chart, int minutes, double? msd, string family, double level,
            bool passed = true, int keys = 4, string player = "Guest") =>
            new(msd, passed ? 0.97 : 0, 1, "test", start.AddMinutes(minutes),
                new RankEstimate { SystemId = family, Value = level.ToString(), NumericValue = level },
                Passed: passed, Replay: new ReplayStamp(Guid.NewGuid(), chart, "r", "v", player, "", passed, "Same title", 100),
                Keys: keys, Profile: msd.HasValue ? new(0.97, msd.Value, Enumerable.Repeat(msd.Value, 7).ToArray()) : null,
                StableAccuracy: passed ? .97 : null, IsVibro: false);
        Play[] plays = [
            Attempt("a", 0, 10, "rc-dan", 3), Attempt("a", 20, 18, "rc-dan", 7),
            Attempt("b", 25, 14, "rc-dan", 5), Attempt("c", 30, 16, "ln-dan", 4),
            Attempt("a", 40, null, "rc-dan", 10, false), Attempt("a", 50, 36, "rc-dan", 11, keys: 7),
            Attempt("a", 60, 38, "rc-dan", 12, player: "Friend")
        ];
        var zone = TimeZoneInfo.CreateCustomTimeZone("test+4", TimeSpan.FromHours(4), "test", "test");
        var report = LocalProgressReport.Build(plays, "guest", 4, zone, "v");
        Assert.Equal(5, report.Attempts);
        Assert.Equal(3, report.RatingCharts);
        Assert.NotNull(report.PlayerRating);
        Assert.Equal(5, report.Rc!.NumericValue);
        Assert.Equal(4, report.Ln!.NumericValue);
        Assert.Equal(3, report.Charts.Count);
        Assert.False(report.Charts[0].Attempts[0].Passed);
        Assert.Equal(18, report.Charts[0].BestMsd);
        Assert.Equal(new ProgressDay(new(2026, 12, 9), 4, 3, 16, 18, 0.97), report.Days[0]);
        Assert.Equal(new ProgressDay(new(2026, 12, 8), 1, 1, 10, 10, 0.97), report.Days[1]);
        var failed = LocalProgressReport.Build([plays[4]], "Guest", 4, zone, "v");
        Assert.Null(failed.PlayerRating);
        Assert.Null(failed.Rc);
        Assert.Null(failed.Days[0].BestMsd);
        Assert.Null(failed.Days[0].MedianMsd);
        Assert.Null(failed.Days[0].BestAccuracy);
        var even = LocalProgressReport.Build([plays[1], plays[2], plays[4]], "Guest", 4, zone, "v");
        Assert.Equal(16, Assert.Single(even.Days).MedianMsd);
    }

    [Fact]
    public void HistoryKeepsDistinctRevisionsWhileTheProfileKeepsItsExistingChartGrouping()
    {
        var first = new Play(15, .96, 1, "test", DateTimeOffset.UnixEpoch, Passed: true,
            Replay: new(Guid.NewGuid(), "revision-a", "", "v", "Player", "NM", true, "Chart", 0),
            Chart: "osu-19", Keys: 4, Profile: new(.97, 15, Enumerable.Repeat(15d, 7).ToArray()), StableAccuracy: .96);
        var newerRevision = first with
        {
            CapturedAt = first.CapturedAt.AddDays(1),
            Replay = first.Replay! with
            {
                Id = Guid.NewGuid(),
                ChartHash = "revision-b"
            },
            Passed = false,
            Msd = null,
            Accuracy = .999,
            StableAccuracy = .999
        };
        var report = LocalProgressReport.Build([first, newerRevision], "Player", 4, TimeZoneInfo.Utc, "v");
        Assert.Equal(2, report.Charts.Count);
        Assert.Null(report.Charts[0].BestPass);
        Assert.Same(first, report.Charts[1].BestPass);
        Assert.NotEqual(report.Charts[0].Identity, report.Charts[1].Identity);
        Assert.Null(report.Days[0].BestAccuracy);
        Assert.Equal(1, report.RatingCharts);
        Assert.Equal(EtternaPlayerRating.Current([first], "v")!.Overall, report.PlayerRating);
    }

    [Fact]
    public void VibroAndUnclassifiedLegacyScoresCannotRaiseThePersonalDan()
    {
        Play Attempt(string title, int rank, bool? vibro) => new(39, .98, 1, "test", DateTimeOffset.UnixEpoch,
            new()
            {
                SystemId = "rc-dan",
                NumericValue = rank
            }, Passed: true, Replay: new(Guid.NewGuid(), title, "", "v", "Player", "", true, title, 0),
            Keys: 4, IsVibro: vibro);
        Play[] scores = [Attempt("Artist – Normal", 8, false), Attempt("Artist – Vibro Pack 5", 14, null),
            Attempt("Artist – Anthem [VIBRO]", 14, false), Attempt("Unnamed", 15, true), Attempt("Unclassified", 15, null)];
        var report = LocalProgressReport.Build(scores, "Player", 4, TimeZoneInfo.Utc, "v");
        Assert.Equal(8, report.Rc!.NumericValue);
        Assert.True(report.NeedsRatingImport);
        Assert.Equal(scores.Length, report.Attempts);
        Assert.Equal(39, report.Charts.Single(c => c.Title == "Unnamed").BestMsd);
    }

    [Fact]
    public void EtternaUsesWifePbsAtTwoRatesAndAveragesSevenIndependentSkills()
    {
        double[] values = [10, 13, 15, 18, 20, 25, 30];
        Play Attempt(double rate, double wife, double overall, double[] skills, string version = "current") =>
            new(55, 0.99, rate, "MinaCalc", DateTimeOffset.UnixEpoch, Passed: true,
                Replay: new(Guid.NewGuid(), "chart", "", version, "Player", "", true, "Chart", 1234),
                Keys: 4, Profile: new EtternaScoreSsr(wife, overall, skills));
        var best = Attempt(1, 0.9995, 25, values);
        Play[] plays = [
            best, Attempt(1, 0.998, 60, [60, 60, 60, 60, 60, 60, 60]),
            Attempt(1.15, 0.95, 28, values.Select(n => n + 2).ToArray()),
            Attempt(1.2, 0.98, 23, [40, 40, 40, 40, 40, 40, 40]),
            Attempt(1.4, 1, 65, values, "obsolete"), best with { Passed = false, Rate = 2 },
            best with { Profile = null, Rate = 1.5 }
        ];
        var profile = LocalProgressReport.Build(plays, "Player", 4, TimeZoneInfo.Utc, "current");
        Assert.Equal(1, profile.RatingCharts);
        Assert.True(profile.NeedsRatingImport);
        Assert.Equal(16.584, profile.PlayerRating!.Value, 3);
        Assert.Equal(55, profile.Charts.Single().BestMsd);
        var seven = LocalProgressReport.Build([best with { Keys = 7 }], "Player", 7, TimeZoneInfo.Utc, "current");
        Assert.Null(seven.PlayerRating);
        Assert.Single(seven.Charts);
    }

    [Fact]
    public void SkillRatingMatchesEtternaReferenceAcrossProfileSizes()
    {
        // v0.75.1 aggregate_skill with native erfc and float32 search steps.
        Assert.Equal(0.0105, EtternaPlayerRating.AggregateSkill([0]), 4);
        Assert.Equal(15.078, EtternaPlayerRating.AggregateSkill([20]), 3);
        Assert.Equal(30.744, EtternaPlayerRating.AggregateSkill(Enumerable.Range(10, 26).Select(n => (float)n).ToArray()), 3);
        Assert.Equal(100f, EtternaPlayerRating.AggregateSkill([160]));
    }
}

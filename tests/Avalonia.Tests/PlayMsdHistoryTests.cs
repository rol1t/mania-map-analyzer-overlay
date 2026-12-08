using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class PlayMsdHistoryTests
{
    [Fact]
    public async Task FailedWriteKeepsLiveRatingAndCanBeRetried()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var directory = Path.Combine(temp.FullName, "history");
            File.WriteAllText(directory, "blocks directory creation");
            var history = new PlayMsdHistory(directory);
            var chart = Chart("101", "map", 1, DateTimeOffset.UtcNow, 0.99);
            var (live, stored) = await history.ApplyResultAsync(chart, Analysis(17), default);
            Assert.Equal(PlaySaveStatus.WriteFailed, stored);
            Assert.Equal(17, live.Difficulty.PerformanceMsd);
            File.Delete(directory);
            Assert.Equal(PlaySaveStatus.Stored, (await history.ApplyResultAsync(chart, live, default)).Status);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public async Task RestoresMostRecentRatedPlayAfterRestartAndIgnoresUnratedOrOlderPlays()
    {
        var directory = Directory.CreateTempSubdirectory("overlay-play-msd-test-");
        try
        {
            var history = new PlayMsdHistory(directory.FullName);
            var now = DateTimeOffset.UtcNow;
            var first = Chart("101", "first revision", 1.2, now, 0.99);
            var second = Chart("101", "second revision", 0.9, now.AddSeconds(1), 0.965);
            await history.ApplyAsync(first, Analysis(24.36), default);
            await history.ApplyAsync(second, Analysis(21.5), default);
            await history.ApplyAsync(first, Analysis(24.36), default);

            var reopened = new PlayMsdHistory(directory.FullName);
            var selected = await reopened.ApplyAsync(Chart("101", "second revision", 1, now.AddSeconds(2)), new(), default);
            var unrated = await reopened.ApplyAsync(Chart("101", "second revision", 1, now.AddSeconds(3), 0.81), new(), default);

            Assert.Equal(21.5, selected.Difficulty.PerformanceMsd);
            Assert.Equal(0.965, selected.Difficulty.PerformanceAccuracy);
            Assert.Equal(0.9, selected.Difficulty.PerformanceRate);
            Assert.Equal("MinaCalc", selected.Difficulty.PerformanceProvider);
            Assert.Equal(selected.Difficulty, unrated.Difficulty);
            Assert.Single(directory.EnumerateFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("101", "102", "chart file", "chart file")]
    [InlineData("0", "0", "local chart A", "local chart B")]
    public async Task DoesNotShowAnotherChartsResult(string firstId, string otherId, string firstFile, string otherFile)
    {
        var directory = Directory.CreateTempSubdirectory("overlay-play-msd-test-");
        try
        {
            var history = new PlayMsdHistory(directory.FullName);
            var now = DateTimeOffset.UtcNow;
            await history.ApplyAsync(Chart(firstId, firstFile, 1, now, 0.99), Analysis(24.36), default);

            var other = await history.ApplyAsync(Chart(otherId, otherFile, 1, now), new(), default);
            var restored = await history.ApplyAsync(Chart(firstId, firstFile, 1, now), new(), default);

            Assert.Null(other.Difficulty.PerformanceMsd);
            Assert.Equal(24.36, restored.Difficulty.PerformanceMsd);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SavesPlayDanAndAccuracyTraceWithTheResult()
    {
        var directory = Directory.CreateTempSubdirectory("overlay-play-msd-test-");
        try
        {
            var history = new PlayMsdHistory(directory.FullName);
            var now = DateTimeOffset.UtcNow;
            var chart = Chart("101", "chart file", 1, now, 0.978) with
            {
                FinalJudgements = new TosuScoreJudgements(94, 2, 0, 0, 0, 4),
                FinalAccuracyTimeline = [new(1000, 1), new(3000, 0.978)]
            };
            var produced = Analysis(21.5);
            produced = produced with
            {
                Difficulty = produced.Difficulty with
                {
                    Keys = 4
                },
                Ranks = [new RankEstimate { SystemId = "rc-dan", IsPrimary = true, Value = "Reform 4 mid", NumericValue = 4.11 }]
            };

            await history.ApplyAsync(chart, produced, default);
            var restored = await new PlayMsdHistory(directory.FullName).ApplyAsync(Chart("101", "chart file", 1, now), new(), default);

            Assert.Equal(4.11, restored.Difficulty.PerformanceDan?.NumericValue);
            Assert.Equal("Reform 4+", restored.Difficulty.PerformanceDan?.Value);
            Assert.Equal(chart.FinalAccuracyTimeline.ToArray(), restored.Difficulty.PerformanceAccuracyTimeline);

            var underBar = PlayDanRating.Estimate(chart with
            {
                FinalJudgements = new TosuScoreJudgements(95, 0, 0, 0, 0, 5)
            }, produced);
            Assert.Equal(3.6, underBar?.NumericValue);
            var belowWindow = PlayDanRating.Estimate(chart with
            {
                FinalJudgements = new TosuScoreJudgements(90, 0, 0, 0, 0, 10)
            }, produced);
            Assert.Null(belowWindow);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static TosuBeatmapSnapshot Chart(string id, string raw, double rate, DateTimeOffset time, double? accuracy = null) =>
        new(new BeatmapIdentity(id, string.Empty), raw, new TosuBeatmapMetadata(), rate, [], time)
        {
            FinalAccuracy = accuracy
        };

    private static AnalysisSnapshot Analysis(double msd) => new()
    {
        Difficulty = new DifficultySnapshot { PerformanceMsd = msd, PerformanceProvider = "MinaCalc" }
    };
}

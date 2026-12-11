using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class PlayMsdHistoryTests
{

    [Fact]
    public async Task ArchiveSummarySkipsAccuracyTimelineLargerThanStreamingBuffer()
    {
        var directory = Directory.CreateTempSubdirectory("overlay-play-msd-summary-test-");
        try
        {
            var replay = new ReplayStamp(Guid.NewGuid(), "chart-hash", "replay-hash", "v1", "Player", "NM", true,
                "Song [Insane]", 123);
            var timeline = Enumerable.Range(0, 20_000)
                .Select(index => new PlayAccuracyPoint(index * 20, 0.97))
                .ToArray();
            var result = new PlayMsdHistory.PlayResult(20, 0.97, 1, "MinaCalc", DateTimeOffset.UtcNow,
                AccuracyTimeline: timeline, Passed: true, Replay: replay, Chart: "osu-101", Keys: 4);
            var archive = directory.CreateSubdirectory("lazer-replays");
            var path = Path.Combine(archive.FullName, replay.Id.ToString("N") + ".json");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

            var restored = Assert.Single(await new PlayMsdHistory(directory.FullName).ReadArchiveAsync(default));

            Assert.Equal(result.Msd, restored.Msd);
            Assert.Equal(replay.Id, restored.Replay!.Id);
            Assert.Null(restored.AccuracyTimeline);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ArchiveReadersShareSummariesAndReceiveWritesWithoutReopeningOldReplays()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var writer = new PlayMsdHistory(dir.FullName);
            var reader = new PlayMsdHistory(dir.FullName);
            var chart = Chart("101", "chart", 1, DateTimeOffset.UtcNow, .97) with
            {
                FinalAccuracyTimeline = [new(100, 1), new(200, .97)]
            };
            var analysis = new AnalysisSnapshot { Difficulty = new() { Keys = 4, PerformanceMsd = 20, PerformanceProvider = "MinaCalc" } };
            var first = new ReplayStamp(Guid.NewGuid(), "map1", "r1", "v", "Player", "NM", true, "Song", 1);
            await writer.ApplyResultAsync(chart, analysis, default, first);
            var cold = await reader.ReadArchiveAsync(default);
            Assert.Null(Assert.Single(cold).AccuracyTimeline);
            var file = Path.Combine(dir.FullName, "lazer-replays", first.Id.ToString("N") + ".json");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Same(cold, await writer.ReadArchiveAsync(default));
                var second = first with
                {
                    Id = Guid.NewGuid(),
                    ReplayHash = "r2"
                };
                await writer.ApplyResultAsync(chart, analysis, default, second);
                var updated = await reader.ReadArchiveAsync(default);
                Assert.Equal(2, updated.Count);
                Assert.All(updated, play => Assert.Null(play.AccuracyTimeline));
                Assert.Single(cold);
            }
            await writer.ApplyResultAsync(chart, analysis, default, first with
            {
                TotalScore = 2
            });
            Assert.Equal(2, (await reader.ReadArchiveAsync(default)).Single(p => p.Replay!.Id == first.Id).Replay!.TotalScore);
            Assert.Equal(2, (await reader.ApplySavedOsuAsync(101, new(), default)).Difficulty.PerformanceAccuracyTimeline!.Count);
            File.Delete(file);
            Assert.Single(await reader.ReadArchiveAsync(default, reload: true));
            Assert.Single(await writer.ReadArchiveAsync(default));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ArchiveSummaryPreservesAccuracyWhenReplayModsAreUnknown()
    {
        var directory = Directory.CreateTempSubdirectory("overlay-unknown-mods-summary-test-");
        try
        {
            var replay = new ReplayStamp(Guid.NewGuid(), new string('a', 64), "", "v1", "Player", "", true,
                "Song [Insane]", 809615, "lazer")
            {
                BeatmapMd5 = new string('b', 32),
                ModsKnown = false
            };
            var result = new PlayMsdHistory.PlayResult(19.45, .9483, 1, "MinaCalc", DateTimeOffset.UtcNow,
                Passed: true, Replay: replay, Chart: "osu-5615896", Keys: 4, StableAccuracy: .9556);
            var archive = directory.CreateSubdirectory("lazer-replays");
            var path = Path.Combine(archive.FullName, replay.Id.ToString("N") + ".json");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

            var restored = Assert.Single(await new PlayMsdHistory(directory.FullName).ReadArchiveAsync(default, verifyVibro: false));

            Assert.Equal(result.Accuracy, restored.Accuracy);
            Assert.Equal(result.StableAccuracy, restored.StableAccuracy);
            Assert.False(restored.Replay!.ModsKnown);
            Assert.Null(restored.AccuracyTimeline);
        }
        finally
        {
            directory.Delete(true);
        }
    }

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
    public async Task OldNamedVibroIsExcludedOnFirstReadWithoutReplayingTheScore()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var replay = new ReplayStamp(Guid.NewGuid(), new string('a', 32), "", "v", "Player", "DT", true,
                "Various Artists – Vibro Pack 5 [Shooting Stars]", 123);
            var old = new PlayMsdHistory.PlayResult(32, .98, 1.5, "MinaCalc", DateTimeOffset.UtcNow,
                new RankEstimate { SystemId = "rc-dan", Value = "Delta++", NumericValue = 14 }, Passed: true, Replay: replay, Keys: 4);
            var json = JsonSerializer.SerializeToNode(old, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
            json.Remove("isVibro");
            var path = temp.CreateSubdirectory("lazer-replays");
            await File.WriteAllTextAsync(Path.Combine(path.FullName, replay.Id.ToString("N") + ".json"), json.ToJsonString());

            var restored = Assert.Single(await new PlayMsdHistory(temp.FullName).ReadArchiveAsync(default));
            Assert.True(restored.IsVibro);
            Assert.Null(restored.VerifiedDan);
            Assert.False(restored.NeedsVibroCheck);
            Assert.Equal(old.Msd, restored.Msd);
            Assert.Equal(old.Rate, restored.Rate);
        }
        finally
        {
            temp.Delete(true);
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
            var vibro = produced with
            {
                Difficulty = produced.Difficulty with
                {
                    Vibro = new(45, 19)
                }
            };
            var excluded = await history.ApplyAsync(chart with
            {
                FinalPlayedAt = now.AddMinutes(1)
            }, vibro, default);
            Assert.Null(excluded.Difficulty.PerformanceDan);
            Assert.Equal(21.5, excluded.Difficulty.PerformanceMsd);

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

using System.Globalization;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class OfflineGameTests
{
    [Fact]
    public void NativeEtternaRatesInterpolateEachAxisAndRejectMissingRates()
    {
        var rows = string.Join(':', Enumerable.Range(0, 14).Select(i => string.Join(',', Enumerable.Repeat((10 + i).ToString(CultureInfo.InvariantCulture), 8))));
        Assert.Equal(13, EtternaLibrary.AtRate(rows, 1)![0]);
        Assert.Equal(12.5, EtternaLibrary.AtRate(rows, .95)![6]);
        Assert.Null(EtternaLibrary.AtRate(rows, 2.1));
        Assert.Null(EtternaLibrary.AtRate("10,11", .7));
    }
    [Fact]
    public void EtternaSelectionExpiresWhenTheGameStopsUpdating()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var key = "X" + new string('a', 40);
            var file = Path.Combine(root.CreateSubdirectory("Save").FullName, "ManiaOverlaySelection.txt");
            File.WriteAllLines(file, [key, "0.95"]);
            Assert.Equal((key, 0.95), ExternalGameSession.LocalSelection(root.FullName));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
            Assert.Null(ExternalGameSession.LocalSelection(root.FullName));
            File.WriteAllLines(file, [key, "NaN"]);
            Assert.Null(ExternalGameSession.LocalSelection(root.FullName));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void StableMergesReplayAndDatabaseRecordsWithoutReorderingJudgements()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var hash = new string('b', 32);
            var at = DateTime.UtcNow;
            void WriteScore(BinaryWriter writer, bool db)
            {
                writer.Write((byte)3);
                writer.Write(20250107);
                void Str(string value)
                {
                    writer.Write((byte)11);
                    writer.Write(value);
                }
                Str(hash);
                Str("Player");
                Str("replay");
                foreach (var n in new ushort[] { 1, 2, 3, 4, 5, 6 })
                {
                    writer.Write(n);
                }

                writer.Write(5000);
                writer.Write((ushort)10);
                writer.Write(false);
                writer.Write(64);
                writer.Write((byte)0);
                writer.Write(at.Ticks);
                writer.Write(db ? -1 : 1);
                if (!db)
                {
                    writer.Write((byte)0);
                }

                writer.Write(0L);
            }
            using (var db = new BinaryWriter(File.Create(Path.Combine(dir.FullName, "scores.db"))))
            {
                db.Write(20250107);
                db.Write(1);
                db.Write((byte)11);
                db.Write(hash);
                db.Write(1);
                WriteScore(db, true);
            }
            var file = Path.Combine(dir.CreateSubdirectory("Replays").FullName, "a.osr");
            using (var replay = new BinaryWriter(File.Create(file)))
            {
                WriteScore(replay, false);
            }

            var library = new StableLibrary(dir.FullName);
            var saved = Assert.Single(library.Scores(default));
            Assert.True(saved.InDatabase);
            Assert.Equal(file, saved.ReplayPath);
            Assert.Equal(new[] { 4, 1, 5, 2, 3, 6 }, saved.Counts.ToArray());
            Assert.Equal(at.Ticks, saved.At.UtcTicks);

            var next = Path.Combine(Path.GetDirectoryName(file)!, "next.osr");
            at = at.AddSeconds(1);
            using (var writer = new BinaryWriter(File.Create(next)))
            {
                WriteScore(writer, false);
            }
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            using (File.Open(Path.Combine(dir.FullName, "scores.db"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                if (OperatingSystem.IsWindows())
                {
                    using (File.Open(next, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        Assert.Empty(library.ReadScoreChanges([next], default));
                    }
                }
                var additional = Assert.Single(library.ReadScoreChanges(OperatingSystem.IsWindows() ? [] : [next], default));
                Assert.Equal(next, additional.ReplayPath);
                Assert.False(additional.InDatabase);
                Assert.Empty(library.ReadScoreChanges([], default));
            }
            File.Delete(next);
            Assert.Empty(library.ReadScoreChanges([next], default));
            File.SetLastWriteTimeUtc(Path.Combine(dir.FullName, "scores.db"), DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(saved, Assert.Single(library.ReadScoreChanges([], default)));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void OnlyUnambiguousTitlesCanDriveALiveWidget()
    {
        var a = new InstalledChart("aa", "A – B", 4, 5, 1, 60000, Difficulty: "C");
        static ExternalHistory Index(params InstalledChart[] charts) =>
            new(charts.ToDictionary(c => c.Hash, c => new StableChart(c, "")));
        var index = Index(a);
        Assert.Equal("aa", index.FindTitle("A - B [C]"));
        Assert.Equal("aa", index.FindTitle("a – b [c]"));
        Assert.Null(Index(a, a with
        {
            Hash = "bb"
        }).FindTitle("A - B [C]"));
        Assert.Null(index.FindTitle("A - B [D]"));
        var nested = a with
        {
            Song = "A – B [Remix]",
            Difficulty = "C [1.5x]"
        };
        Assert.Equal("aa", Index(nested).FindTitle("A - B [Remix] [C [1.5x]]"));
        var native = new StableChart(a, "", "作曲家 – 曲 [C]");
        var aliases = new ExternalHistory(new Dictionary<string, StableChart> { [a.Hash] = native });
        Assert.Equal("aa", aliases.FindTitle("作曲家 - 曲 [C]"));
        Assert.Equal("aa", aliases.FindTitle("A - B [C]"));
        Assert.Null(aliases.FindTitle("作曲家 - 曲 [D]"));
    }
    [Fact]
    public void RecommendationsUseInstalledStarsAndExcludeUnknownSvWhenRequested()
    {
        var profile = new RatingProfile(20, Enumerable.Repeat(20f, 7).ToArray(), 5);
        CatalogChart Chart(string hash, double demand, double? stars, string? sv, int id = 1)
        {
            var data = new PracticeChartData(Enumerable.Repeat(demand, 7).ToArray(), null, demand, sv is null ? null : new(sv, 2, 1));
            var variant = new FarmVariant(1, stars ?? 0, 1200, 30, "Reform 5 mid", null, 0.025, data);
            return new(new(hash, hash, 4, stars, id, 120000, AwardsPp: true), data with
            {
                Farm = [variant]
            });
        }
        CatalogChart[] catalog = [Chart("warm", 16, 3, "none"), Chart("stretch", 21, 9, "light"),
            Chart("hidden", 17, 8, null), Chart("native", 16, null, "none", 0)];
        var cleared = new Services.PlayMsdHistory.PlayResult(16, .97, 1, "MinaCalc", DateTimeOffset.UnixEpoch,
            Passed: true, Keys: 4, StableAccuracy: .97,
            Replay: new(Guid.NewGuid(), "warm", "", "", "Player", "NM", true, "Warm", 0, "lazer"));
        var history = new HomeAttemptHistory([cleared], "Player", LocalLibrary.OsuMania);
        string[] Find(PracticeCategory cat, bool only = false, bool noSv = false, int pp = 10) =>
            PracticeAdvisor.Recommend(catalog, profile, history, 4, cat, only, noSv, new Models.PpRange(pp, null),
                playerDans: new(new()
                {
                    NumericValue = 5,
                    Value = "Reform 5"
                }, null))
                .Select(x => x.Entry.Chart.Hash).ToArray();
        Assert.Equal(["stretch"], Find(PracticeCategory.Stretch));
        Assert.Equal(["native"], Find(PracticeCategory.Clearable, noSv: true));
        Assert.Equal(["hidden", "stretch", "warm"], Find(PracticeCategory.Farm));
        Assert.Equal(["warm"], Find(PracticeCategory.Farm, true, true));
        Assert.DoesNotContain("warm", Find(PracticeCategory.Farm, pp: 100));
        var unranked = catalog[0] with
        {
            Chart = catalog[0].Chart with
            {
                AwardsPp = false
            }
        };
        Assert.Empty(PracticeAdvisor.Recommend([unranked], profile, null, 4, PracticeCategory.Farm, false, false, new Models.PpRange(1, null)));
        Assert.Contains("warm", Find(PracticeCategory.Warmup));
    }
    [Fact]
    public void FarmTargetsUseEachModsStarsAndPenalizeBothDanLadders()
    {
        var demands = new PracticeChartData(null, null, 17);
        var easy = new FarmVariant(1.5, 5, 750, 375, "Reform 3 mid", "LN 2 mid", 0.5, demands);
        var hardLn = easy with
        {
            Ln = "LN 9 mid"
        };
        var hardRc = easy with
        {
            Rc = "Reform 10 mid"
        };
        CatalogChart Chart(string hash, FarmVariant variant) => new(new(hash, hash, 4, 3, 42, 80000, AwardsPp: true),
            demands with
            {
                Farm = [variant, variant with { Rate = 0.75, Stars = 2 }]
            });
        var catalog = new[] { Chart("hard rc", hardRc), Chart("hard ln", hardLn), Chart("easy", easy) };
        var results = PracticeAdvisor.Recommend(catalog, null, null, 4, PracticeCategory.Farm, false, false, new Models.PpRange(100, null));
        Assert.Equal(new[] { "easy", "hard ln", "hard rc" }, results.Select(c => c.Entry.Chart.Hash));
        Assert.All(results, r => Assert.Equal(1.5, r.Variant!.Rate));
        var expected = 8 * Math.Pow(4.85, 2.2) * 0.85 * 1.075;
        Assert.Equal(expected, results[0].Pp!.Value, 8);
        var shown = PracticeAdvisor.DisplayPp(expected);
        Assert.Empty(PracticeAdvisor.Recommend(catalog, null, null, 4, PracticeCategory.Farm, false, false, new Models.PpRange(100, shown - 1)));
    }

    [Theory]
    [InlineData(0.75)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void FarmRateFiltersTheCatalogBeforeTheResultLimit(double rate)
    {
        var data = new PracticeChartData(null, null, 18);
        var normal = new FarmVariant(1, 5, 1500, 0, "Reform 4 mid", null, 0, data);
        var variants = data with
        {
            Farm = [normal, normal with { Rate = 0.75, Stars = 4 }, normal with { Rate = 1.5, Stars = 6 }]
        };
        var catalog = Enumerable.Range(1, 30).Select(id =>
            new CatalogChart(new($"hash-{id}", $"Map {id}", 4, 5, id, 90000, AwardsPp: true), variants));

        var results = PracticeAdvisor.Recommend(catalog, null, null, 4, PracticeCategory.Farm,
            onlyClearable: false, excludeSv: false, ppRange: new Models.PpRange(1, null), farmRate: rate);

        Assert.Equal(24, results.Length);
        Assert.All(results, result => Assert.Equal(rate, result.Variant!.Rate));
    }

    [Fact]
    public async Task StableAndLazerLatestRemainIndependentForSameOwnerAndOnlineId()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var history = new Services.PlayMsdHistory(dir.FullName) { Player = "P" };
            var at = DateTimeOffset.UtcNow;
            Infrastructure.Tosu.TosuBeatmapSnapshot Map(string client) => new(new("42", "hash"), "chart", new(), 1, [], at)
            {
                FinalClient = client,
                FinalAccuracy = .98
            };
            var stable = Map("stable");
            await history.ApplyResultAsync(stable, new()
            {
                Difficulty = new()
                {
                    PerformanceMsd = 12,
                    PerformanceProvider = "stable",
                    Keys = 4
                }
            }, default,
                new(Guid.NewGuid(), "hash", "", "v", "P", "NM", true, "chart", 1, "stable"));
            Assert.Null((await history.ApplySavedOsuAsync(42, new(), default)).Difficulty.PerformanceMsd);
            Assert.Equal(12, (await history.ApplySavedLocalAsync(stable, new(), default)).Difficulty.PerformanceMsd);
        }
        finally { dir.Delete(true); }
    }
}

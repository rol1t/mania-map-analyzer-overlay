using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;
using Microsoft.Data.Sqlite;
using Xunit;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public class ReplayHistoryTests
{
    private static Play PlayAt(int day, double? msd, string title = "one", string source = "lazer") =>
        new(msd, .95, 1, "local", DateTimeOffset.UnixEpoch.AddDays(day), Passed: true, StableAccuracy: .96,
            Replay: new(Guid.NewGuid(), title, "", "v", "player", "", true, title, 0, source), Keys: 4);

    [Fact]
    public void SortsBeforePagingAndSearchesAllCharts()
    {
        var plays = Enumerable.Range(0, 15).Select(i => PlayAt(i, 30 - i, $"chart {i:D2}")).Append(PlayAt(20, null, "unrated"));
        var report = LocalProgressReport.Build(plays.Append(PlayAt(18, 2, "chart 01")), "player", 4, TimeZoneInfo.Utc, "v");
        var recent = ChartHistory.Find(report.Charts, "", HistorySort.Recent);
        Assert.Equal("unrated", recent[0].Title);
        var highest = ChartHistory.Find(report.Charts, "", HistorySort.HighestMsd);
        Assert.Equal("chart 00", highest[0].Title);
        Assert.Equal("unrated", highest[^1].Title);
        Assert.Equal("chart 01", ChartHistory.Find(report.Charts, "", HistorySort.MostPlayed)[0].Title);
        Assert.Equal("chart 00", Assert.Single(ChartHistory.Find(report.Charts, "ART 00", HistorySort.Recent)).Title);
        Assert.Equal(1, ChartHistory.LastPage(highest.Length, 12));
        Assert.Equal(0, ChartHistory.LastPage(12, 12));
    }

    [Fact]
    public void UsesClientClearScaleAndNeverAwardsAFailedClear()
    {
        var osu = PlayAt(1, 20) with
        {
            Rate = 1.5,
            Accuracy = .945
        };
        Assert.Equal("cleared", ChartHistory.Achievement(osu));
        Assert.Equal("almost", ChartHistory.Achievement(osu with
        {
            StableAccuracy = .95
        }));
        Assert.Equal("94.50%", ChartHistory.FormatDisplayAccuracy(osu with
        {
            StableAccuracy = .95996
        }, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        Assert.Contains("95.99%", ChartHistory.FormatStableAccuracyNote(osu with
        {
            StableAccuracy = .95996
        }, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        var stable = osu with
        {
            Replay = osu.Replay! with
            {
                Source = "stable"
            },
            Accuracy = .95996,
            StableAccuracy = null
        };
        Assert.Equal("95.99%", ChartHistory.FormatDisplayAccuracy(stable, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("passed", ChartHistory.Achievement(osu with
        {
            StableAccuracy = .94999
        }));
        var native = PlayAt(1, 20, source: "etterna") with
        {
            Accuracy = .93,
            StableAccuracy = null
        };
        Assert.Equal("cleared", ChartHistory.Achievement(native));
        Assert.Equal("failed", ChartHistory.Achievement(native with
        {
            Passed = false
        }));
    }

    [Fact]
    public void OsuJudgementPaletteUsesLazerColorsInJudgementOrder()
    {
        Assert.Equal(new[] { "#55D6E8", "#45B8F5", "#B7E64B", "#70CB55", "#FFD04A", "#FF526B" },
            Enumerable.Range(0, 6).Select(ReplayJudgementPalette.ForOsu));
    }

    [Fact]
    public void AggregatesHandsByNoteExcludingCenterAndMissesFromUr()
    {
        ReplayNote[] notes = [new(1, 0, -10, 1), new(2, 1, 10, 1), new(3, 1, null, 0),
            new(22, 2, 0, 1), new(44, 4, null, 0)];
        var result = ReplayBreakdown.Build(notes, 5, false)!;
        Assert.Equal(100, result.Left!.Ur!.Value, 6);
        Assert.Equal(200d / 3, result.Left.Percent, 6);
        Assert.Equal(1, result.Right!.Notes);
        Assert.Null(result.Lanes[3]);
        Assert.Equal(2, result.Misses.Count);
        Assert.Equal(notes, result.Notes);
        Assert.Equal(new double?[] { -10, 10, null, 0, null }, result.Notes.Select(n => n.OffsetMs));
    }

    [Fact]
    public void AFailedOsuReplayNeverAttributesMissesToTheUnplayedTail()
    {
        var map = new OsuManiaBeatmap("x", 4, Enumerable.Range(0, 10).Select(i => new OsuManiaHitObject(i.ToString(), 1000 * (i + 1), 0, false)));
        var play = PlayAt(1, null) with
        {
            Passed = false,
            Rate = 2
        };
        ReplayInputEvent[] events = [new(1020, 0, ReplayInputKind.Press, 0, 1), new(1980, 0, ReplayInputKind.Press, 1, 1)];
        var detail = ReplayInspection.InspectOsu(map, events, play, [2, 0, 0, 0, 0, 1], 2, 8, false);
        Assert.Equal("verified", detail.Message);
        Assert.Equal(1.5, Assert.Single(detail.Timing!.Misses).Position);
        Assert.Equal(100, detail.Timing.Total.Ur);
        Assert.Null(ReplayInspection.InspectOsu(map, events, play, [1, 0, 0, 0, 0, 2], 1, 8, false).Timing);
    }

    [Fact]
    public async Task ReplayTimingReopensFromDiskUntilItsInputOrTimingModelChanges()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var play = PlayAt(1, 20);
            var calls = 0;
            Task<ReplayInspection> Inspect()
            {
                calls++;
                return Task.FromResult(new ReplayInspection("verified", [1, 0, 0, 0, 0, 0], 1,
                    ReplayBreakdown.Build([new ReplayNote(1, 0, -4, 1)], 4, false)));
            }
            Task<ReplayInspection> Load(string model, string revision) =>
                ReplayInspection.ReadOrInspectAsync(root.FullName, model, play, [1, 0, 0, 0, 0, 0], revision, Inspect, default);
            await Load("v1", "a");
            Assert.Equal(-4, (await Load("v1", "a")).Timing!.Notes.Single().OffsetMs);
            Assert.Equal(1, calls);
            await Load("v2", "a");
            await Load("v2", "b");
            Assert.Equal(3, calls);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void NativeReplayUsesBpmChangesAndRealTimeAtRate()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, "Cache"));
            using (var db = new SqliteConnection($"Data Source={folder.FullName}/Cache/cache.db;Pooling=False"))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE songs(ID,OFFSET,BPMS,STOPS,DELAYS,WARPS);
                    CREATE TABLE steps(CHARTKEY,SONGID,TIMINGDATAID);
                    CREATE TABLE timingdatas(ID,OFFSET,BPMS,STOPS,DELAYS,WARPS);
                    INSERT INTO songs VALUES(1,0,'0=60,4=120','','','');
                    INSERT INTO steps VALUES('chart',1,NULL);
                    """;
                cmd.ExecuteNonQuery();
            }
            var key = "S" + new string('a', 40);
            var path = Directory.CreateDirectory(Path.Combine(folder.FullName, "Save", "ReplaysV2"));
            File.WriteAllLines(Path.Combine(path.FullName, key), ["0 -0.01 0", "48 0.01 0", "288 1.0 3", "H 300 3"]);
            var score = new EtternaScore("p", "profile", key, "chart", "", DateTimeOffset.UnixEpoch, 2, .93, true, 20, null, "", [2, 0, 0, 0, 0, 1]);
            var result = EtternaReplayData.Read(folder.FullName, score, 4, default)!;
            Assert.False(result.Beats);
            Assert.Equal(2.5, Assert.Single(result.Misses).Position);
            Assert.Equal(100, result.Total.Ur);
            Assert.Null(EtternaReplayData.Read(folder.FullName, score with
            {
                Judgements = [1, 0, 0, 0, 0, 0]
            }, 4, default));
            File.Delete(Path.Combine(path.FullName, key));
            var inputs = Directory.CreateDirectory(Path.Combine(folder.FullName, "Save", "InputData"));
            using (var file = File.Create(Path.Combine(inputs.FullName, key + "z")))
            using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Compress))
            using (var writer = new StreamWriter(gzip))
            {
                writer.WriteLine($"chart {key} 2.000000 0 0 nomods 0 3");
                writer.WriteLine("0 1 -0.02 0 -0.01 1 3");
                writer.WriteLine("0 1 1.02 48 0.01 1 3");
                writer.WriteLine("X 3 288 1 3");
            }
            var fromInputs = EtternaReplayData.Read(folder.FullName, score, 4, default)!;
            Assert.Equal(result.Total, fromInputs.Total);
            Assert.Equal(result.Misses.ToArray(), fromInputs.Misses.ToArray());
        }
        finally { folder.Delete(true); }
    }
}

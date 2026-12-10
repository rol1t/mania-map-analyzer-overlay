using System.Security.Cryptography;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Realms;
using Realms.Schema;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LazerLibraryTests
{
    [Fact]
    public async Task RatesAndRestoresOnlyTheMatchingLocalAttemptWithoutCredentials()
    {
        var dir = Directory.CreateTempSubdirectory("lazer-library-");
        try
        {
            var bytes = Encoding.UTF8.GetBytes("osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n[HitObjects]\n64,192,1000,1,0:0:0:0:\n");
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var path = dir.CreateSubdirectory(Path.Combine("files", hash[..1], hash[..2]));
            await File.WriteAllBytesAsync(Path.Combine(path.FullName, hash), bytes);
            var md5 = LocalBeatmapChecksum.BeatmapChecksum(bytes);
            var map = new LazerSelection(new BeatmapSnapshot { Id = "123" }, 123, 0.95, 3, true, md5, "HT");
            var end = DateTimeOffset.UtcNow;
            WriteScores(Path.Combine(dir.FullName, "client.realm"), hash, md5, end);
            var coverHash = new string('b', 64);
            var coverDir = dir.CreateSubdirectory(Path.Combine("files", coverHash[..1], coverHash[..2]));
            var coverPath = Path.Combine(coverDir.FullName, coverHash);
            await File.WriteAllBytesAsync(coverPath, [1]);
            var attempt = new LazerCompletedPlay(map, end.AddMinutes(-2), end);
            using var library = new LazerLibrary(dir.FullName);
            Assert.Equal(new LazerChartAssets(hash, coverPath), library.FindChartAssets(map));
            Assert.Equal(new LazerChartAssets(hash, coverPath), library.FindChartAssets(map with
            {
                OnlineId = 0,
                Beatmap = new()
                {
                    Title = "Test title",
                    Artist = "Test artist",
                    Version = "Hard",
                    Mapper = "Test author"
                }
            }));
            Assert.Null(library.FindChartAssets(map with
            {
                BeatmapHash = new string('f', 32)
            }));
            Assert.Null(library.FindScore(attempt with
            {
                Map = map with
                {
                    Rate = 1
                }
            }));
            Assert.Null(library.FindScore(attempt with
            {
                StartedAt = end.AddHours(1),
                EndedAt = end.AddHours(2)
            }));
            var score = Assert.IsType<LocalLazerScore>(library.FindScore(attempt));
            Assert.Equal(0.98, score.Score.Accuracy);
            var history = new PlayMsdHistory(dir.FullName);
            var service = new LazerPlayRating(library, history, (input, _) =>
            {
                Assert.Equal(0.95, input.Rate);
                Assert.Equal(Encoding.UTF8.GetString(bytes), input.RawBeatmap);
                Assert.Null(input.Offsets);
                return Task.FromResult<LazerPlayMsdResult?>(new(15.5, false, new LocalLazerChart(4, 0, new([],
                    [new RankEstimate { SystemId = "rc-dan", Value = "Reform 5", IsPrimary = true }]))));
            });
            Assert.Equal("tracker.score_saved", await service.RateAsync(attempt, _ => { }, CancellationToken.None));
            var saved = await history.ApplySavedOsuAsync(123, new(), CancellationToken.None);
            Assert.Equal(15.5, saved.Difficulty.PerformanceMsd);
            Assert.Equal(0.95, saved.Difficulty.PerformanceRate);
            Assert.NotNull(saved.Difficulty.PerformanceDan);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task ImportSeparatesPlayersAndRecoversLatestResultAfterRetryOrRecalculation()
    {
        var dir = Directory.CreateTempSubdirectory("replay-import-");
        try
        {
            var bytes = Encoding.UTF8.GetBytes("osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n[HitObjects]\n64,192,1000,1,0:0:0:0:\n");
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var files = dir.CreateSubdirectory(Path.Combine("files", hash[..1], hash[..2]));
            await File.WriteAllBytesAsync(Path.Combine(files.FullName, hash), bytes);
            WriteScores(Path.Combine(dir.FullName, "client.realm"), hash, LocalBeatmapChecksum.BeatmapChecksum(bytes), DateTimeOffset.UtcNow);
            using var library = new LazerLibrary(dir.FullName);
            var entries = library.ListReplays(default);
            var history = new PlayMsdHistory(dir.FullName) { Player = "Player" };
            Assert.Equal(4, entries.Count);
            var calls = 0;
            var installed = new LocalAnalysisVersions("3.0.3", "0.72.3", "0.74.0", "0.75.0").Replay;
            Task<ReplayImportProgress> Run(string player, string? version = null) =>
                LazerReplayImport.RunAsync(entries, player, library, history, (_, _) =>
                {
                    calls++;
                    return Task.FromResult<LazerPlayMsdResult?>(new(17, false));
                }, version ?? installed, new Progress<ReplayImportProgress>(), default);

            Assert.Equal(new ReplayImportProgress(3, 3), await Run("player"));
            Assert.Equal(2, calls);
            var last = (await history.ApplySavedOsuAsync(123, new(), default)).Difficulty;
            Assert.False(last.PerformancePassed);
            Assert.Null(last.PerformanceMsd);
            Assert.Null(last.PerformanceDan);
            Assert.Equal(0.5, last.PerformanceAccuracy);
            Assert.Equal(new ReplayImportProgress(1, 1), await Run("Other"));
            Assert.Equal(3, calls);
            Assert.False((await history.ApplySavedOsuAsync(123, new(), default)).Difficulty.PerformancePassed);
            foreach (var pointer in Directory.GetFiles(Path.Combine(dir.FullName, "players"), "*.json", SearchOption.AllDirectories))
            {
                File.Delete(pointer);
            }
            foreach (var file in Directory.GetFiles(Path.Combine(dir.FullName, "lazer-replays"), "*.json"))
            {
                var json = await File.ReadAllTextAsync(file);
                await File.WriteAllTextAsync(file, json.Replace(installed, "1-C70647E6AC8F0AE34B24DB3457DBA7C0A7331770D3161D89AA79AF69EC7956F4"));
            }
            history = new PlayMsdHistory(dir.FullName) { Player = "Player" };
            Assert.All(await history.ReadArchiveAsync(default), p => Assert.Equal(installed, p.Replay!.Calculator));
            Assert.Equal(new ReplayImportProgress(3, Cached: 3), await Run("Player"));
            Assert.Equal(3, calls);
            Assert.False((await history.ApplySavedOsuAsync(123, new(), default)).Difficulty.PerformancePassed);
            Assert.Equal(3, (await Run("Player", "v2")).Processed);
            Assert.Equal(5, calls);
            var archive = await history.ReadArchiveAsync(default);
            Assert.Equal(4, archive.Count);
            Assert.All(archive, p => Assert.Equal(1024, p.Replay!.TotalScore));
        }
        finally { dir.Delete(recursive: true); }
    }

    private static void WriteScores(string path, string hash, string md5, DateTimeOffset end)
    {
        var config = new RealmConfiguration(path)
        {
            IsDynamic = true,
            Schema = new RealmSchema.Builder
            {
                new ObjectSchema.Builder("Ruleset") { Property.Primitive("OnlineID", RealmValueType.Int) },
                new ObjectSchema.Builder("User") { Property.Primitive("Username", RealmValueType.String) },
                new ObjectSchema.Builder("Metadata") { Property.Primitive("Artist", RealmValueType.String), Property.Primitive("Title", RealmValueType.String),
                    Property.Primitive("BackgroundFile", RealmValueType.String), Property.Object("Author", "User") },
                new ObjectSchema.Builder("Beatmap") { Property.Primitive("OnlineID", RealmValueType.Int),
                    Property.Object("Metadata", "Metadata"), Property.Primitive("Status", RealmValueType.Int),
                    Property.Object("BeatmapSet", "BeatmapSet"),
                    Property.Primitive("DifficultyName", RealmValueType.String),
                    Property.Primitive("Hash", RealmValueType.String), Property.Primitive("MD5Hash", RealmValueType.String) },
                new ObjectSchema.Builder("File") { Property.Primitive("Hash", RealmValueType.String) },
                new ObjectSchema.Builder("Usage") { Property.Primitive("Filename", RealmValueType.String), Property.Object("File", "File") },
                new ObjectSchema.Builder("BeatmapSet") { Property.ObjectList("Files", "Usage") },
                new ObjectSchema.Builder("Score") { Property.Object("Ruleset", "Ruleset"), Property.Object("BeatmapInfo", "Beatmap"),
                    Property.Primitive("ID", RealmValueType.Guid), Property.Object("User", "User"), Property.Primitive("TotalScore", RealmValueType.Int),
                    Property.Primitive("Date", RealmValueType.Date), Property.Primitive("Rank", RealmValueType.Int),
                    Property.Primitive("DeletePending", RealmValueType.Bool), Property.Primitive("IsLegacyScore", RealmValueType.Bool),
                    Property.Primitive("BeatmapHash", RealmValueType.String), Property.Primitive("Mods", RealmValueType.String),
                    Property.Primitive("Statistics", RealmValueType.String), Property.Primitive("Accuracy", RealmValueType.Double),
                    Property.Primitive("OnlineID", RealmValueType.Int), Property.ObjectList("Files", "Usage") }
            }
        };
        using var db = Realm.GetInstance(config);
        db.Write(() =>
        {
            var mode = db.DynamicApi.CreateObject("Ruleset");
            mode.DynamicApi.Set("OnlineID", 3);
            var map = db.DynamicApi.CreateObject("Beatmap");
            map.DynamicApi.Set("OnlineID", 123);
            map.DynamicApi.Set("Hash", hash);
            map.DynamicApi.Set("MD5Hash", md5);
            map.DynamicApi.Set("DifficultyName", "Hard");
            var metadata = db.DynamicApi.CreateObject("Metadata");
            metadata.DynamicApi.Set("Artist", "Test artist");
            metadata.DynamicApi.Set("Title", "Test title");
            metadata.DynamicApi.Set("BackgroundFile", "background.png");
            var author = db.DynamicApi.CreateObject("User");
            author.DynamicApi.Set("Username", "Test author");
            ((dynamic)metadata).Author = author;
            ((dynamic)map).Metadata = metadata;
            var set = db.DynamicApi.CreateObject("BeatmapSet");
            var cover = db.DynamicApi.CreateObject("File");
            cover.DynamicApi.Set("Hash", new string('b', 64));
            var coverUsage = db.DynamicApi.CreateObject("Usage");
            coverUsage.DynamicApi.Set("Filename", "background.png");
            ((dynamic)coverUsage).File = cover;
            set.DynamicApi.GetList<IRealmObjectBase>("Files").Add(coverUsage);
            ((dynamic)map).BeatmapSet = set;
            var file = db.DynamicApi.CreateObject("File");
            file.DynamicApi.Set("Hash", new string('e', 64));
            var usage = db.DynamicApi.CreateObject("Usage");
            usage.DynamicApi.Set("Filename", "score.osr");
            ((dynamic)usage).File = file;
            foreach (var (rank, offset, accuracy, username) in new[] { (4, -1, 0.98, "Player"), (-1, 3, 0.5, "Player"), (4, 1, 0.91, "Player"), (4, 5, 0.89, "Other") })
            {
                var row = db.DynamicApi.CreateObject("Score");
                dynamic links = row;
                links.Ruleset = mode;
                links.BeatmapInfo = map;
                var user = db.DynamicApi.CreateObject("User");
                user.DynamicApi.Set("Username", username);
                links.User = user;
                var score = row.DynamicApi;
                if (rank >= 0)
                {
                    score.GetList<IRealmObjectBase>("Files").Add(usage);
                }
                score.Set("ID", Guid.NewGuid());
                score.Set("TotalScore", 1024);
                score.Set("Date", end.AddSeconds(offset));
                score.Set("Rank", rank);
                score.Set("BeatmapHash", hash);
                score.Set("Mods", """[{"acronym":"HT","settings":{"speed_change":0.95}}]""");
                score.Set("Statistics", """{"perfect":100}""");
                score.Set("Accuracy", accuracy);
            }
        });
    }
}

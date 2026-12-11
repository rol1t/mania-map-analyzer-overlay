using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Realms;
using Realms.Exceptions;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

// Each query opens a fresh read-only snapshot on its calling thread. Realm objects
// and live collections must never cross an await or escape the snapshot.
internal sealed class LazerLibrary(string storage, bool useExactStorage = false) : IDisposable
{
    private readonly object _gate = new();
    private string? _snapshot;
    private (string Path, long Size, DateTime Modified, string Header)? _revision;
    private string Files => useExactStorage ? Path.Combine(storage, "files") : LazerLocalReplays.ResolveFilesDirectory(storage);

    private Realm? Open()
    {
        var path = Path.Combine(Path.GetDirectoryName(Files)!, "client.realm");
        if (!File.Exists(path))
        {
            return null;
        }
        // Realm .NET maps IsReadOnly to Immutable. An immutable mapping directly
        // over the game's live writer would have no transaction pin.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var before = Revision(file);
        if (_revision != before)
        {
            _revision = null;
            _snapshot ??= Path.GetTempFileName();
            using (var destination = new FileStream(_snapshot, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Position = 0;
                file.CopyTo(destination);
            }
            if (before != Revision(file))
            {
                return null;
            }

            _revision = before;
        }
        return Realm.GetInstance(new RealmConfiguration(_snapshot!) { IsReadOnly = true, IsDynamic = true });
    }

    private static (string Path, long Size, DateTime Modified, string Header) Revision(FileStream file)
    {
        Span<byte> header = stackalloc byte[24];
        file.Position = 0;
        file.ReadExactly(header);
        return (file.Name, file.Length, File.GetLastWriteTimeUtc(file.Name), Convert.ToHexString(header));
    }

    internal LazerChartAssets? FindChartAssets(LazerSelection map)
    {
        lock (_gate)
        {
            return FindChartAssetsCore(map);
        }
    }

    private LazerChartAssets? FindChartAssetsCore(LazerSelection map)
    {
        try
        {
            using var db = Open();
            if (db is null)
            {
                return null;
            }

            var maps = db.DynamicApi.All("Beatmap");
            var candidates = map.OnlineId > 0
                ? maps.Filter("OnlineID == $0", map.OnlineId)
                : maps.Filter("Metadata.Title == $0 AND Metadata.Artist == $1 AND DifficultyName == $2",
                    map.Beatmap.Title, map.Beatmap.Artist, map.Beatmap.Version);
            var matches = candidates.AsEnumerable().Where(m => Matches(m, map))
                .DistinctBy(m => m.DynamicApi.Get<string>("Hash")).Take(2).ToArray();
            if (matches.Length != 1)
            {
                return null;
            }

            var chart = matches[0];
            var hash = chart.DynamicApi.Get<string>("Hash");
            try
            {
                var cover = ReadCoverPath(chart);
                return new(hash, File.Exists(cover) ? cover : null);
            }
            catch (Exception ex) when (IsStorageError(ex))
            {
                AppLogger.Debug("Reading the selected lazer chart artwork", ex.GetType().Name);
                return new(hash, null);
            }
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            AppLogger.Debug("Reading the local lazer beatmap index", ex.Message);
            return null;
        }
    }

    public IReadOnlyList<InstalledChart> ListPracticeCharts(CancellationToken token)
    {
        lock (_gate)
        {
            var files = Files;
            using var db = Open() ?? throw new IOException("Could not open the local osu!lazer library.");
            var rows = db.DynamicApi.All("Beatmap").Filter(
                "Ruleset.OnlineID == 3 AND BeatmapSet.DeletePending == false");
            var charts = new Dictionary<string, InstalledChart>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var fields = row.DynamicApi;
                var hash = fields.Get<string>("Hash");
                if (hash.Length != 64 || !hash.All(Uri.IsHexDigit) || !File.Exists(Path.Combine(files, hash[..1], hash[..2], hash)))
                {
                    continue;
                }

                var metadata = fields.Get<IRealmObjectBase>("Metadata").DynamicApi;
                var song = metadata.Get<string>("Artist") + " – " + metadata.Get<string>("Title");
                var stars = fields.Get<double>("StarRating");
                var keys = (int)Math.Round(fields.Get<IRealmObjectBase>("Difficulty").DynamicApi.Get<float>("CircleSize"));
                var status = fields.Get<int>("Status");
                var cover = ReadCoverPath(row);
                charts.TryAdd(hash, new(hash, song, keys, stars > 0 && double.IsFinite(stars) ? stars : null,
                    status == -4 ? 0 : fields.Get<int>("OnlineID"), fields.Get<double>("Length"), status is 1 or 2, cover,
                    Difficulty: fields.Get<string>("DifficultyName"), Md5: fields.Get<string>("MD5Hash")));
            }
            return charts.Values.OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    private string? ReadCoverPath(IRealmObjectBase chart)
    {
        var fields = chart.DynamicApi;
        var background = fields.Get<IRealmObjectBase>("Metadata").DynamicApi.Get<string?>("BackgroundFile");
        if (string.IsNullOrWhiteSpace(background))
        {
            return null;
        }

        var set = fields.Get<IRealmObjectBase>("BeatmapSet");
        var usage = set.DynamicApi.GetList<IRealmObjectBase>("Files").FirstOrDefault(file =>
            string.Equals(file.DynamicApi.Get<string>("Filename"), background, StringComparison.OrdinalIgnoreCase));
        return FilePath(usage?.DynamicApi.Get<IRealmObjectBase?>("File")?.DynamicApi.Get<string>("Hash"));
    }

    public LocalLazerScore? FindScore(LazerCompletedPlay attempt)
    {
        lock (_gate)
        {
            return FindScoreCore(attempt);
        }
    }

    private LocalLazerScore? FindScoreCore(LazerCompletedPlay attempt)
    {
        try
        {
            using var db = Open();
            if (db is null)
            {
                return null;
            }

            var recent = db.DynamicApi.All("Score").Filter(
                "Date >= $0 AND Date <= $1 AND Ruleset.OnlineID == 3 AND IsLegacyScore == false AND DeletePending == false SORT(Date DESC)",
                attempt.StartedAt, attempt.EndedAt);
            foreach (var row in recent)
            {
                var fields = row.DynamicApi;
                var beatmap = fields.Get<IRealmObjectBase?>("BeatmapInfo");
                var hash = fields.Get<string>("BeatmapHash");
                if (beatmap is null || !Matches(beatmap, attempt.Map) || hash != beatmap.DynamicApi.Get<string>("Hash"))
                {
                    continue;
                }

                var local = ReadScore(row, beatmap, hash);
                if (local is not null && Math.Abs(local.Score.Rate - attempt.Map.Rate) <= 0.000001 &&
                    string.Join(',', local.Score.Mods) == attempt.Map.ModKey)
                {
                    return local;
                }
            }
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is JsonException)
        {
            AppLogger.Debug("Reading the local lazer score", ex.Message);
        }
        return null;
    }

    internal LocalLazerScore? FindReplay(Guid id)
    {
        lock (_gate)
        {
            using var db = Open();
            var row = db?.DynamicApi.All("Score").Filter("ID == $0", id).FirstOrDefault();
            var beatmap = row?.DynamicApi.Get<IRealmObjectBase?>("BeatmapInfo");
            var hash = row?.DynamicApi.Get<string>("BeatmapHash");
            return row is not null && hash is not null && beatmap?.DynamicApi.Get<string>("Hash") == hash
                ? ReadScore(row, beatmap!, hash) : null;
        }
    }

    // Materialize ordinary values before closing the Realm transaction.
    public IReadOnlyList<IndexedLazerReplay> ListReplays(CancellationToken token)
    {
        lock (_gate)
        {
            using var db = Open() ?? throw new IOException("Could not open the local osu!lazer client.realm snapshot.");
            var rows = db.DynamicApi.All("Score").Filter(
                "Ruleset.OnlineID == 3 AND IsLegacyScore == false AND DeletePending == false SORT(Date DESC)");
            var replays = new List<IndexedLazerReplay>();
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var fields = row.DynamicApi;
                    var beatmap = fields.Get<IRealmObjectBase?>("BeatmapInfo");
                    var hash = fields.Get<string>("BeatmapHash");
                    if (beatmap is null || beatmap.DynamicApi.Get<string>("Hash") != hash ||
                        ReadScore(row, beatmap, hash) is not { } score)
                    {
                        continue;
                    }
                    // BeatmapOnlineStatus.LocallyModified (-4) can retain the original online ID.
                    var id = beatmap.DynamicApi.Get<int>("Status") == -4 ? 0 : beatmap.DynamicApi.Get<int>("OnlineID");
                    replays.Add(new(score.Id, score.Player, id, score));
                }
                catch (Exception ex) when (IsStorageError(ex) || ex is JsonException)
                {
                    AppLogger.Warning("Skipping an unreadable local lazer score", ex.Message);
                }
            }
            return replays;
        }
    }

    private LocalLazerScore? ReadScore(IRealmObjectBase row, IRealmObjectBase beatmap, string hash)
    {
        var fields = row.DynamicApi;
        var modsJson = fields.Get<string>("Mods");
        using var modsDoc = JsonDocument.Parse(string.IsNullOrEmpty(modsJson) ? "[]" : modsJson);
        var (rate, mods) = LazerBeatmapFeed.ReadMods(modsDoc.RootElement);
        using var stats = JsonDocument.Parse(fields.Get<string>("Statistics"));
        int Count(string name) => LazerBeatmapFeed.Integer(stats.RootElement, name) ?? 0;
        var counts = new TosuScoreJudgements(Count("perfect"), Count("great"), Count("good"), Count("ok"), Count("meh"), Count("miss"));
        var accuracy = fields.Get<double>("Accuracy");
        if (counts.Total == 0 || !double.IsFinite(accuracy) || accuracy is < 0 or > 1)
        {
            return null;
        }

        var replay = fields.GetList<IRealmObjectBase>("Files").FirstOrDefault(f =>
            f.DynamicApi.Get<string>("Filename").EndsWith(".osr", StringComparison.OrdinalIgnoreCase));
        var replayHash = replay?.DynamicApi.Get<IRealmObjectBase?>("File")?.DynamicApi.Get<string>("Hash");
        var score = new OsuSubmittedScore(fields.Get<long>("OnlineID"), fields.Get<DateTimeOffset>("Date"), accuracy,
            rate, mods, counts, beatmap.DynamicApi.Get<string>("MD5Hash"), replayHash is not null,
            LazerBeatmapFeed.ReadModSettingsKey(modsDoc.RootElement), !string.IsNullOrEmpty(modsJson) && LazerBeatmapFeed.ModsKnown(modsDoc.RootElement));
        var player = fields.Get<IRealmObjectBase>("User").DynamicApi.Get<string>("Username");
        var metadata = beatmap.DynamicApi.Get<IRealmObjectBase>("Metadata").DynamicApi;
        var title = metadata.Get<string>("Artist") + " – " + metadata.Get<string>("Title") +
            " [" + beatmap.DynamicApi.Get<string>("DifficultyName") + "]";
        return new(score, hash, FilePath(replayHash), fields.Get<int>("Rank") >= 0, fields.Get<Guid>("ID"), player, title,
            fields.Get<long>("TotalScore"));
    }

    private static bool Matches(IRealmObjectBase map, LazerSelection selection)
    {
        var fields = map.DynamicApi;
        if (selection.BeatmapHash.Length != 0 &&
            !selection.BeatmapHash.Equals(fields.Get<string>("MD5Hash"), StringComparison.OrdinalIgnoreCase) &&
            !selection.BeatmapHash.Equals(fields.Get<string>("Hash"), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (selection.OnlineId > 0)
        {
            return fields.Get<long>("OnlineID") == selection.OnlineId;
        }
        var metadata = fields.Get<IRealmObjectBase>("Metadata").DynamicApi;
        return fields.Get<string>("DifficultyName") == selection.Beatmap.Version &&
            metadata.Get<string>("Title") == selection.Beatmap.Title && metadata.Get<string>("Artist") == selection.Beatmap.Artist &&
            metadata.Get<IRealmObjectBase>("Author").DynamicApi.Get<string>("Username") == selection.Beatmap.Mapper;
    }

    private static bool IsStorageError(Exception ex) => ex is RealmException or IOException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or InvalidCastException or KeyNotFoundException;

    internal string? FilePath(string? hash) => hash is { Length: 64 } && hash.All(Uri.IsHexDigit)
        ? Path.Combine(Files, hash[..1], hash[..2], hash) : null;

    public async Task<byte[]?> ReadChartAsync(string? hash, CancellationToken token)
    {
        if (FilePath(hash) is not { } path)
        {
            return null;
        }

        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is <= 0 or > 4 * 1024 * 1024)
            {
                return null;
            }

            var bytes = new byte[(int)file.Length];
            await file.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            return Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Debug("Reading the local lazer chart", ex.Message);
            return null;
        }
    }

    public void Dispose()
    {
        if (_snapshot is null)
        {
            return;
        }

        try
        {
            File.Delete(_snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Removing temporary lazer index", ex.Message);
        }
    }
}

internal sealed record LocalLazerScore(OsuSubmittedScore Score, string ChartHash, string? ReplayPath, bool Passed, Guid Id,
    string Player, string ChartTitle, long TotalScore);

internal sealed record IndexedLazerReplay(Guid Id, string Player, int ChartId, LocalLazerScore Local);

internal sealed record LazerChartAssets(string Hash, string? Cover);

internal sealed record InstalledChart(string Hash, string Song, int Keys, double? Stars, int OnlineId, double LengthMs,
    bool AwardsPp = false, string? Cover = null, string? BeatmapFile = null, string? Difficulty = null, string? Md5 = null, bool FromStable = false)
{
    public string Title => Difficulty is null ? Song : $"{Song} [{Difficulty}]";
}

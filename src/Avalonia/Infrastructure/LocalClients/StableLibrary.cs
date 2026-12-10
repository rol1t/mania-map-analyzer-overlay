using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal sealed record StableChart(InstalledChart Chart, string File, string? NativeTitle = null);
internal sealed record StableScore(string Player, string Hash, DateTimeOffset At, int Score, int Mods, TosuScoreJudgements Counts, bool InDatabase, string? ReplayPath = null)
{
    internal (string, string, long, int, int) Key => (Player, Hash.ToUpperInvariant(), At.UtcTicks, Mods, Score);
    internal Guid ArchiveId => LocalGames.ArchiveId(FormattableString.Invariant($"stable/{Player}/{Hash}/{At.UtcTicks}/{Mods}/{Score}"));
}

internal sealed class StableLibrary(string root)
{
    private static readonly StringComparer _pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private Dictionary<(string, string, long, int, int), StableScore> _database = [];
    private readonly Dictionary<string, StableScore> _replays = new(_pathComparer);
    private readonly HashSet<string> _lockedReplays = new(_pathComparer);
    private (long Length, DateTime Written)? _databaseStamp;
    internal string[] ReplayDirectories { get; } = [Path.Combine(root, "Data", "r"), Path.Combine(root, "Replays")];

    private static BinaryReader Open(string path) => new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
    private static string Text(BinaryReader reader)
    {
        var marker = reader.ReadByte();
        if (marker == 0)
        {
            return "";
        }

        if (marker != 11)
        {
            throw new InvalidDataException("Invalid osu! database string.");
        }

        var length = reader.Read7BitEncodedInt();
        if (length is < 0 or > 4_194_304)
        {
            throw new InvalidDataException("Invalid osu! string size.");
        }

        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }

        return Encoding.UTF8.GetString(bytes);
    }
    private static int Count(BinaryReader r, int max = 5_000_000)
    {
        var count = r.ReadInt32();
        return count >= 0 && count <= max ? count : throw new InvalidDataException("Invalid osu! record count.");
    }
    private string Songs()
    {
        var config = Path.Combine(root, "osu!." + Environment.UserName + ".cfg");
        if (File.Exists(config))
        {
            foreach (var line in File.ReadLines(config))
            {
                var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (pair.Length == 2 && pair[0] == "BeatmapDirectory" && pair[1].Length > 0)
                {
                    return Path.GetFullPath(pair[1], root);
                }
            }
        }
        return Path.Combine(root, "Songs");
    }
    internal Dictionary<string, StableChart> ReadCharts(CancellationToken token)
    {
        using var r = Open(Path.Combine(root, "osu!.db"));
        var version = r.ReadInt32();
        var songs = Songs();
        r.BaseStream.Seek(13, SeekOrigin.Current);
        Text(r);
        var maps = new Dictionary<string, StableChart>(StringComparer.OrdinalIgnoreCase);
        var total = Count(r);
        for (var i = 0; i < total; i++)
        {
            token.ThrowIfCancellationRequested();
            if (version < 20191106)
            {
                r.ReadInt32();
            }

            var artist = Text(r);
            var nativeArtist = Text(r);
            var title = Text(r);
            var nativeTitle = Text(r);
            Text(r);
            var difficulty = Text(r);
            Text(r);
            var md5 = Text(r);
            var file = Text(r);
            var rankedStatus = r.ReadByte();
            r.BaseStream.Seek(14, SeekOrigin.Current);
            double Difficulty() => version >= 20140609 ? r.ReadSingle() : r.ReadByte();
            Difficulty();
            var keys = (int)Math.Round(Difficulty());
            Difficulty();
            Difficulty();
            r.ReadDouble();
            double? stars = null;
            if (version >= 20140609)
            {
                for (var mode = 0; mode < 4; mode++)
                {
                    var sizes = Count(r, 100000);
                    for (var s = 0; s < sizes; s++)
                    {
                        if (r.ReadByte() != 8)
                        {
                            throw new InvalidDataException("Invalid stable mod rating.");
                        }

                        var mods = r.ReadInt32();
                        double star = r.ReadByte() switch
                        {
                            12 => r.ReadSingle(),
                            13 => r.ReadDouble(),
                            _ => throw new InvalidDataException("Invalid stable star rating.")
                        };
                        if (mode == 3 && mods == 0 && star > 0 && double.IsFinite(star))
                        {
                            stars = star;
                        }
                    }
                }
            }
            r.ReadInt32();
            var length = r.ReadInt32();
            r.ReadInt32();
            r.BaseStream.Seek(Count(r) * 17L, SeekOrigin.Current);
            var id = r.ReadInt32();
            r.BaseStream.Seek(18, SeekOrigin.Current);
            var ruleset = r.ReadByte();
            Text(r);
            Text(r);
            r.ReadInt16();
            Text(r);
            r.BaseStream.Seek(10, SeekOrigin.Current);
            var folder = Text(r);
            r.BaseStream.Seek(version < 20140609 ? 20 : 18, SeekOrigin.Current);
            if (ruleset != 3 || md5.Length != 32 || !md5.All(Uri.IsHexDigit) || file != Path.GetFileName(file) ||
                folder != Path.GetFileName(folder) || folder is "." or ".." || !file.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var path = Path.Combine(songs, folder, file);
            if (File.Exists(path))
            {
                var localized = nativeArtist.Length == 0 && nativeTitle.Length == 0 ? null :
                    $"{(nativeArtist.Length > 0 ? nativeArtist : artist)} – {(nativeTitle.Length > 0 ? nativeTitle : title)} [{difficulty}]";
                maps.TryAdd(md5, new(new(md5, $"{artist} – {title}", keys, stars, id, length, rankedStatus is 4 or 5,
                    BeatmapFile: path, Difficulty: difficulty, FromStable: true), path, localized));
            }
        }
        return maps;
    }
    internal static async Task<byte[]?> ReadChartAsync(StableChart chart, CancellationToken token)
    {
        if (new FileInfo(chart.File).Length is <= 0 or > 4194304)
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(chart.File, token);
        return Convert.ToHexString(MD5.HashData(bytes)).Equals(chart.Chart.Hash, StringComparison.OrdinalIgnoreCase) ? bytes : null;
    }
    internal static (long Length, DateTime Written) FileStamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : (-1, default);
    }

    internal IReadOnlyList<StableScore> Scores(CancellationToken token) => ReadScoreChanges(null, token);

    // A null change set requests a full snapshot (startup or watcher overflow).
    // Otherwise return just the touched scores, unless scores.db itself was replaced.
    internal IReadOnlyList<StableScore> ReadScoreChanges(IReadOnlyCollection<string>? changedPaths, CancellationToken token)
    {
        var dbPath = Path.Combine(root, "scores.db");
        var stamp = FileStamp(dbPath);
        var refreshDatabase = _databaseStamp != stamp;
        if (refreshDatabase)
        {
            var database = new Dictionary<(string, string, long, int, int), StableScore>();
            if (stamp.Length >= 0)
            {
                using var r = Open(dbPath);
                r.ReadInt32();
                var charts = Count(r);
                for (var i = 0; i < charts; i++)
                {
                    token.ThrowIfCancellationRequested();
                    Text(r);
                    var scores = Count(r);
                    for (var j = 0; j < scores; j++)
                    {
                        if (ReadScore(r, null) is { } score)
                        {
                            database[score.Key] = score;
                        }
                    }
                }
            }
            _database = database;
            _databaseStamp = stamp;
        }
        if (!refreshDatabase && changedPaths is { Count: 0 } && _lockedReplays.Count == 0)
        {
            return [];
        }

        var full = changedPaths is null || refreshDatabase;
        var result = full ? new Dictionary<(string, string, long, int, int), StableScore>(_database) : [];
        if (changedPaths is null)
        {
            _replays.Clear();
        }
        IEnumerable<string> paths = changedPaths is null
            ? ReplayDirectories.Where(Directory.Exists).SelectMany(dir => Directory.EnumerateFiles(dir, "*.osr"))
            : _lockedReplays.Count == 0 ? changedPaths : changedPaths.Union(_lockedReplays, _pathComparer).ToArray();
        _lockedReplays.Clear();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                _replays.Remove(path);
                continue;
            }
            try
            {
                using var r = Open(path);
                if (ReadScore(r, path) is { } replay)
                {
                    _replays[path] = replay;
                    if (!full)
                    {
                        result[replay.Key] = replay with
                        {
                            InDatabase = _database.ContainsKey(replay.Key)
                        };
                    }
                }
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                // A writer can release its handle without another change notification.
                _lockedReplays.Add(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
            {
                AppLogger.Debug("Reading a stable replay header", ex.Message);
            }
        }
        if (full)
        {
            foreach (var replay in _replays.Values)
            {
                result[replay.Key] = replay with
                {
                    InDatabase = _database.ContainsKey(replay.Key)
                };
            }
        }
        return result.Values.ToArray();
    }

    private static StableScore? ReadScore(BinaryReader r, string? file)
    {
        var mode = r.ReadByte();
        r.ReadInt32();
        var hash = Text(r);
        var player = Text(r);
        Text(r);
        var great = r.ReadUInt16();
        var ok = r.ReadUInt16();
        var meh = r.ReadUInt16();
        var perfect = r.ReadUInt16();
        var good = r.ReadUInt16();
        var miss = r.ReadUInt16();
        var score = r.ReadInt32();
        r.ReadUInt16();
        r.ReadBoolean();
        var mods = r.ReadInt32();
        Text(r);
        var ticks = r.ReadInt64();
        var size = r.ReadInt32();
        if (file is null)
        {
            if (size != -1)
            {
                throw new InvalidDataException("Invalid stable score entry.");
            }

            r.ReadInt64();
            if ((mods & (1 << 23)) != 0)
            {
                r.ReadDouble();
            }
        }
        else if (size <= 0 || size > r.BaseStream.Length - r.BaseStream.Position)
        {
            return null;
        }

        return mode == 3 && ticks > 0 && ticks <= DateTime.MaxValue.Ticks && hash.Length == 32 && player.Length > 0
            ? new(player, hash, new(ticks, TimeSpan.Zero), score, mods, new(perfect, great, good, ok, meh, miss), file is null, file)
            : null;
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Microsoft.Data.Sqlite;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal sealed record EtternaScore(string Player, string ProfileId, string ScoreKey, string ChartKey, string Title, DateTimeOffset At,
    double Rate, double Accuracy, bool Passed, double? Ssr, EtternaScoreSsr? Profile, string Mods, int[]? Judgements = null);

internal sealed class EtternaLibrary(string root)
{
    private static readonly string[] _names = ["Beginner", "Easy", "Medium", "Hard", "Challenge", "Edit"];
    private static double? Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
    internal IReadOnlyList<CatalogChart> Charts(CancellationToken token, double rate = 1, string? chartKey = null)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "Cache", "cache.db"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT t.CHARTKEY,s.ARTIST,s.TITLE,t.DIFFICULTY,t.STEPSTYPE,t.MSD,t.LASTSECOND-t.FIRSTSECOND,
                COALESCE(d.BPMS,s.BPMS),COALESCE(d.SCROLLS,s.SCROLLS),COALESCE(d.SPEEDS,s.SPEEDS),
                COALESCE(d.STOPS,s.STOPS),COALESCE(d.DELAYS,s.DELAYS),COALESCE(d.WARPS,s.WARPS),
                t.STEPFILENAME,t.CHARTNAME,t.DESCRIPTION,t.SERIALIZEDNOTEDATA
            FROM steps t JOIN songs s ON t.SONGID=s.ID LEFT JOIN timingdatas d ON t.TIMINGDATAID=d.ID
            """;
        if (chartKey is not null)
        {
            query.CommandText += " WHERE t.CHARTKEY=$key";
            query.Parameters.AddWithValue("$key", chartKey);
        }
        using var rows = query.ExecuteReader();
        var result = new Dictionary<string, CatalogChart>(StringComparer.OrdinalIgnoreCase);
        while (rows.Read())
        {
            token.ThrowIfCancellationRequested();
            string Field(int i) => rows.IsDBNull(i) ? "" : rows.GetString(i);
            var key = Field(0);
            var keys = Field(4) switch
            {
                "dance-single" => 4,
                "dance-solo" => 6,
                "kb7-single" => 7,
                "dance-double" => 8,
                "pump-single" => 5,
                "pump-double" => 10,
                _ => 0
            };
            if (keys == 0 || key.Length < 2 || rows.IsDBNull(3))
            {
                continue;
            }

            var location = Field(13);
            var file = Path.IsPathFullyQualified(location) && File.Exists(location) ? location :
                Path.GetFullPath(Path.Combine(root, location.TrimStart('/', '\\')));
            if (!File.Exists(file))
            {
                continue;
            }

            var index = rows.GetInt32(3);
            var difficulty = index >= 0 && index < _names.Length ? _names[index] : index.ToString(CultureInfo.InvariantCulture);
            var song = $"{Field(1)} – {Field(2)}";
            var seconds = rows.IsDBNull(6) ? 0 : rows.GetDouble(6);
            var msd = AtRate(Field(5), rate);
            var scroll = Scroll([Field(7), Field(8), Field(9)], [Field(10), Field(11), Field(12)], seconds / rate);
            var named = (Field(2) + " " + Field(14) + " " + Field(15)).Contains("vibro", StringComparison.OrdinalIgnoreCase);
            VibroInfo? vibro = null;
            var jackProfile = msd is { Length: 8 } && msd[0] > 0 && msd[5] >= 0.95 * msd[0];
            var chordProfile = msd is { Length: 8 } && msd[0] > 0 && msd[6] >= 0.9 * msd[0];
            if ((named || jackProfile || chordProfile) && !rows.IsDBNull(16))
            {
                var noteRows = (byte[])rows.GetValue(16);
                var density = MeasureVibro(noteRows, keys, rate);
                if (named || (jackProfile && density.LaneKps >= 13) ||
                    (chordProfile && DominatedByFastRepeats(noteRows, keys, rate)))
                {
                    vibro = density;
                }
            }
            if (named)
            {
                vibro ??= new(null, null);
            }

            var chart = new InstalledChart(key, song, keys, null, 0, seconds * 1000, Difficulty: difficulty);
            result.TryAdd(key, new(chart, new(keys == 4 && msd is not null && vibro is null ? msd[1..] : null, vibro, msd?[0], scroll), new(file, difficulty)));
        }
        return result.Values.ToArray();
    }

    internal static double[]? AtRate(string encoded, double rate)
    {
        if (!double.IsFinite(rate) || rate is < 0.7 or > 2)
        {
            return null;
        }

        var rows = encoded.Split(':');
        var x = Math.Round(rate * 10 - 7, 6);
        var lo = (int)Math.Floor(x);
        var hi = (int)Math.Ceiling(x);
        if (hi >= rows.Length)
        {
            return null;
        }

        var left = rows[lo].Split(',').Select(Number).ToArray();
        var right = rows[hi].Split(',').Select(Number).ToArray();
        return left.Length == 8 && right.Length == 8 && left.Concat(right).All(v => v is >= 0) ?
            left.Select((v, i) => v!.Value + (right[i]!.Value - v.Value) * (x - lo)).ToArray() : null;
    }
    private static ScrollVelocityInfo? Scroll(string[] tracks, string[] interruptions, double seconds)
    {
        var points = new SortedDictionary<double, List<(int Track, double Value)>>();
        for (var i = 0; i < tracks.Length; i++)
        {
            foreach (var point in tracks[i].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var values = point.Split('=');
                if (values.Length < 2 || Number(values[0]) is not { } beat || Number(values[1]) is not { } value)
                {
                    continue;
                }

                if (!points.TryGetValue(beat, out var at))
                {
                    points[beat] = at = [];
                }

                at.Add((i, value));
            }
        }

        if (points.Count == 0)
        {
            return null;
        }

        double[] state = [120, 1, 1];
        double? previous = null;
        double low = double.PositiveInfinity, high = 0;
        var changes = 0;
        var abrupt = 0;
        foreach (var group in points.Values)
        {
            foreach (var (track, value) in group)
            {
                state[track] = value;
            }

            var speed = state[0] * state[1] * state[2];
            if (previous is { } prev && Math.Abs(speed - prev) > Math.Max(0.001, Math.Abs(prev) * 0.01))
            {
                changes++;
                if (speed * prev <= 0 || Math.Abs(speed / prev) >= 3 || Math.Abs(prev / speed) >= 3)
                {
                    abrupt++;
                }
            }
            low = Math.Min(low, Math.Max(.001, Math.Abs(speed)));
            high = Math.Max(high, Math.Abs(speed));
            previous = speed;
        }
        foreach (var track in interruptions)
        {
            foreach (var point in track.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (point.Split('=') is [_, var v] && Number(v) is > 0)
                {
                    changes++;
                    abrupt++;
                }
            }
        }

        var spread = high / low;
        var density = changes * 60 / Math.Max(1, seconds);
        return new(changes == 0 ? "none" : abrupt >= 6 && density >= 45 ? "memory-like" :
            abrupt > 0 || spread >= 2.5 || changes >= 5 && density >= 30 ? "hard" : "light", changes, Math.Round(spread, 2));
    }

    internal static bool DominatedByFastRepeats(byte[] rows, int keys, double rate)
    {
        var count = 0;
        var repeated = 0;
        var run = 0;
        uint previous = 0;
        double start = 0, last = 0;
        for (var i = 0; i + 8 <= rows.Length; i += 8)
        {
            var mask = BitConverter.ToUInt32(rows, i) & ((1u << keys) - 1);
            var time = BitConverter.ToSingle(rows, i + 4) / rate;
            if (mask == 0 || !double.IsFinite(time))
            {
                continue;
            }
            if (mask != previous || time - last > 0.055)
            {
                if (last - start >= 1)
                {
                    repeated += run;
                }
                start = time;
                run = 0;
            }
            previous = mask;
            last = time;
            run++;
            count++;
        }
        return count > 0 && (repeated + (last - start >= 1 ? run : 0)) * 2 >= count;
    }

    private static VibroInfo MeasureVibro(byte[] rows, int keys, double rate)
    {
        var lanes = Enumerable.Range(0, keys).Select(_ => new Queue<double>()).ToArray();
        var window = new Queue<(double Time, int Count)>();
        var total = 0;
        var peak = 0;
        var peakLane = 0;
        var last = Enumerable.Repeat(double.NegativeInfinity, keys).ToArray();
        for (var i = 0; i + 8 <= rows.Length; i += 8)
        {
            var mask = BitConverter.ToUInt32(rows, i) & ((1u << keys) - 1);
            var t = BitConverter.ToSingle(rows, i + 4) / rate;
            if (!double.IsFinite(t))
            {
                continue;
            }

            while (window.TryPeek(out var first) && first.Time <= t - 1)
            {
                total -= window.Dequeue().Count;
            }

            var count = BitOperations.PopCount(mask);
            window.Enqueue((t, count));
            total += count;
            var fastest = 0;
            for (var k = 0; k < keys; k++)
            {
                var lane = lanes[k];
                if ((mask & (1u << k)) != 0)
                {
                    if (t - last[k] > 0.175)
                    {
                        lane.Clear();
                    }

                    lane.Enqueue(t);
                    last[k] = t;
                }
                while (lane.TryPeek(out var at) && at <= t - 1)
                {
                    lane.Dequeue();
                }

                if (lane.Count >= 7 && last[k] - lane.Peek() >= .7 && t - last[k] <= .175)
                {
                    fastest = Math.Max(fastest, lane.Count);
                }
            }
            if (fastest > 0 && (fastest > peakLane || fastest == peakLane && total > peak))
            {
                peakLane = fastest;
                peak = total;
            }
        }
        return new(peak > 0 ? peak : null, peakLane > 0 ? peakLane : null);
    }

    private static int[]? ReadJudgements(XElement? taps)
    {
        if (taps is null)
        {
            return null;
        }
        string[] names = ["W1", "W2", "W3", "W4", "W5", "Miss"];
        var counts = new int[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            if (taps.Element(names[i]) is { } value &&
                (!int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out counts[i]) || counts[i] < 0))
            {
                return null;
            }
        }
        return counts;
    }

    internal IReadOnlyList<EtternaScore> Scores(CancellationToken token)
    {
        var folder = Path.Combine(root, "Save", "LocalProfiles");
        var scores = new List<EtternaScore>();
        if (!Directory.Exists(folder))
        {
            return scores;
        }

        foreach (var dir in Directory.EnumerateDirectories(folder))
        {
            var path = new[] { "Etterna.xml", "Etterna.xml.gz" }.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);
            if (path is null)
            {
                continue;
            }

            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var gzip = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(file, CompressionMode.Decompress) : null;
            using var xml = XmlReader.Create((Stream?)gzip ?? file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 256 * 1024 * 1024 });
            var doc = XDocument.Load(xml);
            var id = Path.GetFileName(dir);
            var player = (string?)doc.Root?.Element("GeneralData")?.Element("DisplayName");
            if (string.IsNullOrWhiteSpace(player))
            {
                player = id;
            }

            foreach (var chart in doc.Root?.Element("PlayerScores")?.Elements("Chart") ?? [])
            {
                foreach (var group in chart.Elements("ScoresAt"))
                {
                    foreach (var score in group.Elements("Score"))
                    {
                        token.ThrowIfCancellationRequested();
                        string? Field(string name) => (string?)score.Element(name);
                        var key = (string?)chart.Attribute("Key");
                        var scoreKey = (string?)score.Attribute("Key");
                        if (key is null || scoreKey is null || Number((string?)group.Attribute("Rate")) is not > 0 ||
                            !DateTime.TryParseExact(Field("DateTime"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ||
                            Number(Field("WifeScore")) is not { } accuracy || accuracy > 1)
                        {
                            continue;
                        }

                        var ssrs = score.Element("SkillsetSSRs");
                        var overall = Number((string?)ssrs?.Element("Overall"));
                        var skills = EtternaPlayerRating.SkillNames.Select(n => Number((string?)ssrs?.Element(n))).ToArray();
                        var passed = Field("Grade") is { } grade && grade != "Failed" && grade != "Grade_Failed";
                        var norm = Number(Field("SSRNormPercent")) ?? accuracy;
                        var profile = passed && Field("EtternaValid") == "1" && Field("NoChordCohesion") == "1" && Field("SSRCalcVersion") == "527" &&
                            overall is > 0 && skills.All(n => n is >= 0) ? new EtternaScoreSsr(norm, overall.Value, skills.Select(n => n!.Value).ToArray()) : null;
                        scores.Add(new(player, id, scoreKey, key, (string?)chart.Attribute("Song") ?? key, at, Number((string?)group.Attribute("Rate"))!.Value,
                            accuracy, passed, overall is > 0 ? overall : null, profile, Field("Modifiers") ?? "", ReadJudgements(score.Element("TapNoteScores"))));
                    }
                }
            }
        }
        return scores;
    }
}

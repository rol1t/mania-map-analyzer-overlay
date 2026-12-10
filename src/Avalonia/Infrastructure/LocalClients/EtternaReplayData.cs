using System.Globalization;
using System.IO.Compression;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using Microsoft.Data.Sqlite;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal static class EtternaReplayData
{
    internal static bool ValidScoreKey(string key) => key.Length == 41 && key[0] == 'S' && key[1..].All(Uri.IsHexDigit);

    internal static ReplayBreakdown? Read(string root, EtternaScore score, int keys, CancellationToken token) =>
        ValidScoreKey(score.ScoreKey) ? Read(root, score, keys, ReadClock(root, score.ChartKey, out _), token) : null;

    internal static ReplayBreakdown? Read(string root, EtternaScore score, int keys, Func<double, double>? clock, CancellationToken token)
    {
        var path = Path.Combine(root, "Save", "ReplaysV2", score.ScoreKey);
        var notes = new List<ReplayNote>();
        double Position(int row) => clock is null ? row / 48d : Math.Max(0, clock(row / 48d) / score.Rate);
        if (File.Exists(path) && new FileInfo(path).Length is > 0 and <= 33554432)
        {
            if (!ReadFull(path, keys, Position, notes, token))
            {
                notes.Clear();
            }
        }
        if (!MatchesScore(notes, score.Judgements))
        {
            notes.Clear();
            var input = Path.Combine(root, "Save", "InputData", score.ScoreKey);
            if (!ReadInput(input, score, keys, Position, notes, token) || !MatchesScore(notes, score.Judgements))
            {
                return null;
            }
        }
        return ReplayBreakdown.Build(notes, keys, clock is null);
    }

    private static bool MatchesScore(List<ReplayNote> notes, int[]? totals) => notes.Count > 0 &&
        (totals is null || notes.Count == totals.Sum() && notes.Count(n => n.OffsetMs is null) == totals[5]);

    private static bool ReadFull(string path, int keys, Func<int, double> position, List<ReplayNote> notes, CancellationToken token)
    {
        foreach (var line in File.ReadLines(path))
        {
            token.ThrowIfCancellationRequested();
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0 || fields[0] == "H")
            {
                continue;
            }
            if (fields.Length is not (3 or 4) || !int.TryParse(fields[0], out var row) || row < 0 ||
                !double.TryParse(fields[1], CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds) ||
                !int.TryParse(fields[2], out var lane) || lane < 0 || lane >= keys)
            {
                return false;
            }
            // Tap, hold head and lift contribute to TapNoteScores. Mines are separate.
            if (fields.Length == 4 && fields[3] is not ("1" or "2" or "6"))
            {
                continue;
            }
            notes.Add(new(position(row), lane, seconds == 1 ? null : seconds * 1000, Math.Abs(seconds) <= .0225 ? 1 : 0));
        }
        return true;
    }

    private static bool ReadInput(string path, EtternaScore score, int keys, Func<int, double> position, List<ReplayNote> notes, CancellationToken token)
    {
        var compressed = File.Exists(path + "z");
        if (compressed)
        {
            path += "z";
        }
        if (!File.Exists(path) || new FileInfo(path).Length is <= 0 or > 33554432)
        {
            return false;
        }
        using var file = File.OpenRead(path);
        using var gzip = compressed ? new GZipStream(file, CompressionMode.Decompress) : null;
        using var content = new MemoryStream();
        Stream source = (Stream?)gzip ?? file;
        var buffer = new byte[32768];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (content.Length + read > 33554432)
            {
                return false;
            }
            content.Write(buffer, 0, read);
        }
        content.Position = 0;
        using var reader = new StreamReader(content);
        var header = reader.ReadLine()?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (header is not { Length: >= 3 } || header[0] != score.ChartKey || header[1] != score.ScoreKey ||
            !double.TryParse(header[2], CultureInfo.InvariantCulture, out var rate) || Math.Abs(rate - score.Rate) > .00001)
        {
            return false;
        }
        var seen = new HashSet<(int Row, int Lane)>();
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0 || fields[0] is "H" or "M")
            {
                continue;
            }
            var miss = fields[0] == "X";
            if (fields.Length != (miss ? 5 : 7) || !int.TryParse(fields[miss ? 1 : 0], out var lane) || lane < 0 || lane >= keys ||
                !int.TryParse(fields[miss ? 2 : 3], out var row))
            {
                return false;
            }
            var type = fields[miss ? 3 : 5];
            if (row < 0 || type is not ("1" or "2" or "6"))
            {
                continue;
            }
            double? offset = null;
            if (!miss)
            {
                if (fields[1] != (type == "6" ? "0" : "1"))
                {
                    continue;
                }
                if (!double.TryParse(fields[4], CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds))
                {
                    return false;
                }
                if (Math.Abs(seconds) > .18)
                {
                    continue;
                }
                offset = seconds * 1000;
            }
            if (!seen.Add((row, lane)))
            {
                return false;
            }
            notes.Add(new(position(row), lane, offset, offset is >= -22.5 and <= 22.5 ? 1 : 0));
        }
        return true;
    }

    // A warp or a nonstandard timing segment needs Etterna's own clock. Preserve exact beat positions in that case.
    internal static Func<double, double>? ReadClock(string root, string chartKey, out string revision)
    {
        revision = "beats";
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "Cache", "cache.db"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT COALESCE(d.OFFSET,s.OFFSET), COALESCE(d.BPMS,s.BPMS),
                   COALESCE(d.STOPS,s.STOPS), COALESCE(d.DELAYS,s.DELAYS), COALESCE(d.WARPS,s.WARPS)
            FROM steps t JOIN songs s ON t.SONGID=s.ID LEFT JOIN timingdatas d ON t.TIMINGDATAID=d.ID WHERE t.CHARTKEY=$key
            """;
        query.Parameters.AddWithValue("$key", chartKey);
        using var rows = query.ExecuteReader();
        if (!rows.Read() || rows.IsDBNull(0) || rows.IsDBNull(1) ||
            Enumerable.Range(2, 3).Any(i => !rows.IsDBNull(i) && !string.IsNullOrWhiteSpace(rows.GetString(i))))
        {
            return null;
        }
        var offset = rows.GetDouble(0);
        var segments = new SortedDictionary<double, double>();
        foreach (var pair in rows.GetString(1).Split(','))
        {
            var fields = pair.Split('=');
            if (fields.Length != 2 || !double.TryParse(fields[0], CultureInfo.InvariantCulture, out var beat) ||
                !double.TryParse(fields[1], CultureInfo.InvariantCulture, out var bpm) || !double.IsFinite(beat) ||
                !double.IsFinite(bpm) || bpm <= 0 || beat < 0)
            {
                return null;
            }
            segments[beat] = bpm;
        }
        if (!segments.ContainsKey(0) || !double.IsFinite(offset))
        {
            return null;
        }
        var beats = segments.Keys.ToArray();
        var tempos = segments.Values.ToArray();
        var times = new double[beats.Length];
        times[0] = -offset;
        for (var i = 1; i < beats.Length; i++)
        {
            times[i] = times[i - 1] + (beats[i] - beats[i - 1]) * 60 / tempos[i - 1];
        }
        revision = offset.ToString("R", CultureInfo.InvariantCulture) + "/" + rows.GetString(1);
        return beat =>
        {
            var index = Array.BinarySearch(beats, beat);
            index = index >= 0 ? index : ~index - 1;
            return times[index] + (beat - beats[index]) * 60 / tempos[index];
        };
    }
}

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

// Positions are playback seconds when a chart clock is available, or Etterna beats otherwise.
internal sealed record ReplayNote(double Position, int Lane, double? OffsetMs, double Credit);
internal sealed record InputAccuracy(int Notes, int Misses, double Percent, double? MeanMs, double? Ur);
internal sealed record ReplayBreakdown(InputAccuracy Total, InputAccuracy?[] Lanes, InputAccuracy? Left, InputAccuracy? Right,
    IReadOnlyList<ReplayNote> Notes, IReadOnlyList<ReplayNote> Misses, int WindowSize, bool Beats, double End,
    int? PracticeWindow)
{
    internal static ReplayBreakdown? Build(IReadOnlyList<ReplayNote> notes, int keys, bool beats)
    {
        if (keys <= 0 || notes.Count == 0 || notes.Any(n => n.Lane < 0 || n.Lane >= keys))
        {
            return null;
        }
        var width = beats ? 16 : 10;
        var lanes = Enumerable.Range(0, keys).Select(i => Summarize(notes.Where(n => n.Lane == i))).ToArray();
        var ordered = notes.OrderBy(n => n.Position).ThenBy(n => n.Lane).ToArray();
        var misses = ordered.Where(n => n.OffsetMs is null).ToArray();
        var cluster = misses.GroupBy(n => (int)Math.Floor(n.Position / width)).Where(g => g.Count() >= 3)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
        return new(Summarize(notes)!, lanes, Summarize(notes.Where(n => n.Lane < keys / 2)),
            Summarize(notes.Where(n => n.Lane >= (keys + 1) / 2)), ordered, misses, width, beats, ordered[^1].Position, cluster?.Key);
    }

    private static InputAccuracy? Summarize(IEnumerable<ReplayNote> notes)
    {
        var count = 0;
        var hits = 0;
        double credit = 0, mean = 0, squared = 0;
        foreach (var note in notes)
        {
            count++;
            credit += note.Credit;
            if (note.OffsetMs is double offset)
            {
                hits++;
                var delta = offset - mean;
                mean += delta / hits;
                squared += delta * (offset - mean);
            }
        }
        return count == 0 ? null : new(count, count - hits, 100 * credit / count, hits > 0 ? mean : null,
            hits >= 2 ? 10 * Math.Sqrt(Math.Max(0, squared) / hits) : null);
    }
}

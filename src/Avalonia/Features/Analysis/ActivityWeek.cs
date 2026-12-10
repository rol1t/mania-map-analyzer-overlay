namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record ActivityDay(DateOnly Date, int Attempts);

internal sealed record ActivityWeek(DateOnly Start, IReadOnlyList<ActivityDay> Days, bool HasPrevious, bool HasNext)
{
    internal static ActivityWeek From(IReadOnlyList<ProgressDay> history, DateOnly today, DateOnly? requested)
    {
        static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var latest = Monday(today);
        var earliest = history.Count == 0 ? latest : Monday(history.Min(d => d.Date));
        var start = Monday(requested ?? today);
        if (start < earliest)
        {
            start = earliest;
        }
        if (start > latest)
        {
            start = latest;
        }
        var counts = history.Where(d => d.Date >= start && d.Date <= start.AddDays(6) && d.Date <= today)
            .ToDictionary(d => d.Date, d => d.Attempts);
        var days = Enumerable.Range(0, 7).Select(i => start.AddDays(i))
            .Select(date => new ActivityDay(date, counts.GetValueOrDefault(date))).ToArray();
        return new(start, days, start > earliest, start < latest);
    }
}

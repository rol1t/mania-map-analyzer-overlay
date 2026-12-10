using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ActivityWeekTests
{
    [Fact]
    public void DefaultsToThisLocalCalendarWeekAndPagesOverTheYearBoundary()
    {
        var today = new DateOnly(2027, 1, 3); // Sunday
        var history = new[] { new ProgressDay(today.AddDays(-8), 9, 5, 16, 18, .95),
            new ProgressDay(today.AddDays(-6), 4, 4, 18, 20, .98) };
        var current = ActivityWeek.From(history, today, null);
        Assert.Equal(new DateOnly(2026, 12, 28), current.Start);
        Assert.Equal(new[] { 4, 0, 0, 0, 0, 0, 0 }, current.Days.Select(d => d.Attempts));
        Assert.True(current.HasPrevious);
        Assert.False(current.HasNext);
        var previous = ActivityWeek.From(history, today, current.Start.AddDays(-7));
        Assert.Equal(9, previous.Days.Sum(d => d.Attempts));
        Assert.False(previous.HasPrevious);
        Assert.True(previous.HasNext);
        var nextMonday = today.AddDays(1);
        var empty = ActivityWeek.From(history, nextMonday, null);
        Assert.Equal(nextMonday, empty.Start);
        Assert.Equal(7, empty.Days.Count);
        Assert.All(empty.Days, d => Assert.Equal(0, d.Attempts));
        Assert.True(empty.HasPrevious);
    }
}

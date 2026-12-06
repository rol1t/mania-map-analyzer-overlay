using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class WidgetRecoveryQueueTests
{
    [Fact]
    public void CoalescesFailuresAndKeepsTheAnalyzerRestart()
    {
        var queue = new WidgetRecoveryQueue();
        var now = DateTimeOffset.UnixEpoch;

        Assert.Equal(TimeSpan.FromSeconds(1), WidgetRecoveryQueue.Delay);
        Assert.True(queue.Enqueue(now, restartAnalyzer: false));
        Assert.False(queue.Enqueue(now.AddMilliseconds(300), restartAnalyzer: true));
        Assert.True(queue.TryDequeue(out var restartAnalyzer));
        Assert.True(restartAnalyzer);
        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void StopsAContinuousFailureAndResumesAfterAQuietPeriod()
    {
        var queue = new WidgetRecoveryQueue();
        var now = DateTimeOffset.UnixEpoch;

        for (var index = 0; index < 3; index++)
        {
            Assert.True(queue.Enqueue(now.AddSeconds(index), restartAnalyzer: false));
            Assert.True(queue.TryDequeue(out _));
        }

        Assert.False(queue.Enqueue(now.AddSeconds(3), restartAnalyzer: true));
        Assert.True(queue.Enqueue(now.AddSeconds(18), restartAnalyzer: false));
        queue.Reset();
        Assert.False(queue.TryDequeue(out _));
        Assert.True(queue.Enqueue(now.AddSeconds(19), restartAnalyzer: true));
    }
}

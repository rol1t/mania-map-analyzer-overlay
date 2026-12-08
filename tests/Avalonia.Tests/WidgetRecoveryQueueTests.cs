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
        Assert.True(queue.TryDequeue(now.AddSeconds(1), out var restartAnalyzer));
        Assert.True(restartAnalyzer);
        Assert.False(queue.TryDequeue(now.AddSeconds(1), out _));
    }

    [Fact]
    public void PersistentFailureBacksOffAndStillRetriesWithoutANewFrame()
    {
        var queue = new WidgetRecoveryQueue();
        var now = DateTimeOffset.UnixEpoch;

        for (var index = 0; index < 3; index++)
        {
            Assert.True(queue.Enqueue(now.AddSeconds(index), restartAnalyzer: false));
            Assert.Equal(WidgetRecoveryQueue.Delay, queue.RetryDelay);
            Assert.True(queue.TryDequeue(now.AddSeconds(index + 1), out _));
        }

        Assert.True(queue.Enqueue(now.AddSeconds(3), restartAnalyzer: true));
        Assert.Equal(TimeSpan.FromSeconds(15), queue.RetryDelay);
        Assert.True(queue.TryDequeue(now.AddSeconds(18), out var restartAnalyzer));
        Assert.True(restartAnalyzer);
        Assert.True(queue.Enqueue(now.AddSeconds(18), restartAnalyzer: false));
        Assert.Equal(TimeSpan.FromSeconds(15), queue.RetryDelay);
        Assert.True(queue.TryDequeue(now.AddSeconds(33), out _));
        Assert.True(queue.Enqueue(now.AddMinutes(1), restartAnalyzer: false));
        Assert.Equal(WidgetRecoveryQueue.Delay, queue.RetryDelay);
        queue.Reset();
        Assert.False(queue.TryDequeue(now.AddMinutes(1), out _));
        Assert.True(queue.Enqueue(now.AddMinutes(1), restartAnalyzer: true));
    }

    [Fact]
    public void NavigationDiscardsOnlyRecoveryForThePreviousDocument()
    {
        var queue = new WidgetRecoveryQueue();
        var now = DateTimeOffset.UnixEpoch;
        queue.Enqueue(now, restartAnalyzer: false);
        queue.DiscardDocumentFailure();
        Assert.False(queue.TryDequeue(now, out _));
        queue.Enqueue(now, restartAnalyzer: false);
        queue.Enqueue(now, restartAnalyzer: true);
        queue.DiscardDocumentFailure();
        Assert.True(queue.TryDequeue(now, out var restartAnalyzer));
        Assert.True(restartAnalyzer);
    }

    [Fact]
    public void FinishingLoadCancelsOnlyThePendingLoadFailure()
    {
        var queue = new WidgetRecoveryQueue();
        var now = DateTimeOffset.UnixEpoch;
        queue.Enqueue(now, restartAnalyzer: false, onlyWhileLoading: true);
        queue.DiscardDocumentFailure(onlyLoadingFailures: true);
        Assert.False(queue.IsPending);

        queue.Enqueue(now, restartAnalyzer: false, onlyWhileLoading: true);
        queue.Enqueue(now, restartAnalyzer: false);
        queue.DiscardDocumentFailure(onlyLoadingFailures: true);
        Assert.True(queue.TryDequeue(now, out _));
    }
}

using System;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class WidgetRecoveryQueue
{
    public static TimeSpan Delay { get; } = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _quietPeriod = TimeSpan.FromSeconds(15);
    private const int FastAttempts = 3;
    private DateTimeOffset? _lastAttempt;
    private int _attempts;
    private bool _restartAnalyzer;
    private bool _onlyWhileLoading;

    public bool IsPending
    {
        get; private set;
    }

    public TimeSpan RetryDelay { get; private set; } = Delay;

    public bool Enqueue(DateTimeOffset now, bool restartAnalyzer, bool onlyWhileLoading = false)
    {
        if (IsPending)
        {
            _restartAnalyzer |= restartAnalyzer;
            _onlyWhileLoading &= onlyWhileLoading;
            return false;
        }

        if (_lastAttempt is not { } lastAttempt || now - lastAttempt >= _quietPeriod)
        {
            _attempts = 0;
        }

        RetryDelay = _attempts < FastAttempts ? Delay : _quietPeriod;
        IsPending = true;
        _restartAnalyzer = restartAnalyzer;
        _onlyWhileLoading = onlyWhileLoading;
        return true;
    }

    public void DiscardDocumentFailure(bool onlyLoadingFailures = false)
    {
        if (!_restartAnalyzer && (!onlyLoadingFailures || _onlyWhileLoading))
        {
            IsPending = false;
        }
    }

    public bool TryDequeue(DateTimeOffset now, out bool restartAnalyzer)
    {
        restartAnalyzer = _restartAnalyzer;
        if (!IsPending)
        {
            return false;
        }

        IsPending = false;
        _restartAnalyzer = false;
        _lastAttempt = now;
        _attempts++;
        return true;
    }

    public void Reset()
    {
        IsPending = false;
        _restartAnalyzer = false;
        _lastAttempt = null;
        _attempts = 0;
        RetryDelay = Delay;
    }
}

using System;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class WidgetRecoveryQueue
{
    public static TimeSpan Delay { get; } = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _quietPeriod = TimeSpan.FromSeconds(15);
    private const int MaxAttempts = 3;
    private DateTimeOffset? _lastFailure;
    private int _attempts;
    private bool _restartAnalyzer;

    public bool IsPending
    {
        get; private set;
    }

    public bool Enqueue(DateTimeOffset now, bool restartAnalyzer)
    {
        if (_lastFailure is not { } lastFailure || now - lastFailure >= _quietPeriod)
        {
            _attempts = 0;
        }

        _lastFailure = now;
        if (IsPending)
        {
            _restartAnalyzer |= restartAnalyzer;
            return false;
        }

        if (_attempts >= MaxAttempts)
        {
            return false;
        }

        IsPending = true;
        _restartAnalyzer = restartAnalyzer;
        return true;
    }

    public bool TryDequeue(out bool restartAnalyzer)
    {
        restartAnalyzer = _restartAnalyzer;
        if (!IsPending)
        {
            return false;
        }

        IsPending = false;
        _restartAnalyzer = false;
        _attempts++;
        return true;
    }

    public void Reset()
    {
        IsPending = false;
        _restartAnalyzer = false;
        _lastFailure = null;
        _attempts = 0;
    }
}

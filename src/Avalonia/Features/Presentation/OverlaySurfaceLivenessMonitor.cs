using System;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

/// <summary>
/// Restart a quiet native frame loop on a visible window. Replace the surface
/// only if the restarted loop also fails to produce a native frame.
/// </summary>
public sealed class OverlaySurfaceLivenessMonitor
{
    private readonly TimeSpan _staleAfter;
    private readonly Action _requestFrame;
    private readonly Action _recover;
    private readonly Func<DateTimeOffset> _getUtcNow;
    private readonly Action<Exception>? _recoveryFailed;
    private readonly object _gate = new();
    private DateTimeOffset _lastActivity;
    private bool _expected;
    private bool _recoveryInProgress;
    private int _drawsUntilResumed;

    public OverlaySurfaceLivenessMonitor(
        TimeSpan staleAfter,
        Action requestFrame,
        Action recover,
        Func<DateTimeOffset>? getUtcNow = null,
        Action<Exception>? recoveryFailed = null)
    {
        if (staleAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(staleAfter),
                staleAfter,
                "The stale-frame interval must be positive.");
        }

        _staleAfter = staleAfter;
        _requestFrame = requestFrame ?? throw new ArgumentNullException(nameof(requestFrame));
        _recover = recover ?? throw new ArgumentNullException(nameof(recover));
        _getUtcNow = getUtcNow ?? (() => DateTimeOffset.UtcNow);
        _recoveryFailed = recoveryFailed;
        _lastActivity = _getUtcNow();
    }

    public void ObserveFrame()
    {
        lock (_gate)
        {
            _lastActivity = _getUtcNow();
            if (_drawsUntilResumed > 0)
            {
                _drawsUntilResumed--;
            }
        }
    }

    public void SetExpected(bool expected)
    {
        lock (_gate)
        {
            if (expected && !_expected)
            {
                // A newly visible or newly attached surface gets one complete
                // stale interval to produce its first frame.
                _lastActivity = _getUtcNow();
            }

            _expected = expected;
            if (!expected)
            {
                _drawsUntilResumed = 0;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _expected = false;
            _drawsUntilResumed = 0;
            _recoveryInProgress = false;
            _lastActivity = _getUtcNow();
        }
    }

    public void Check()
    {
        bool requestFrame;
        lock (_gate)
        {
            if (!_expected || _recoveryInProgress || _getUtcNow() - _lastActivity < _staleAfter)
            {
                return;
            }

            _recoveryInProgress = true;
            _lastActivity = _getUtcNow();
            requestFrame = _drawsUntilResumed == 0;
            // DrawRequested precedes GPU readback. A second draw confirms the
            // previous one completed and the adapter scheduled its successor.
            _drawsUntilResumed = requestFrame ? 2 : 0;
        }

        try
        {
            if (requestFrame)
            {
                _requestFrame();
            }
            else
            {
                _recover();
            }
        }
        catch (Exception exception)
        {
            try
            {
                _recoveryFailed?.Invoke(exception);
            }
            catch
            {
                // Diagnostics must not break the watchdog or UI dispatcher.
            }
        }
        finally
        {
            lock (_gate)
            {
                _recoveryInProgress = false;
            }
        }
    }
}

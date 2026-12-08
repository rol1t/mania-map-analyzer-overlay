using System;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

/// <summary>
/// After a quiet interval, ask the visible document for a frame. Recover only
/// if neither a compositor frame nor the matching reply arrives in the next interval.
/// </summary>
public sealed class OverlaySurfaceLivenessMonitor
{
    private readonly TimeSpan _staleAfter;
    private readonly Action<long> _requestFrame;
    private readonly Action _recover;
    private readonly Func<DateTimeOffset> _getUtcNow;
    private readonly Action<Exception>? _recoveryFailed;
    private readonly object _gate = new();
    private DateTimeOffset _lastActivity;
    private bool _expected;
    private bool _recoveryInProgress;
    private long _nextProbe;
    private long? _pendingProbe;

    public OverlaySurfaceLivenessMonitor(
        TimeSpan staleAfter,
        Action<long> requestFrame,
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
            _pendingProbe = null;
        }
    }

    public void ObserveProbeReply(long probe)
    {
        lock (_gate)
        {
            if (_pendingProbe == probe)
            {
                _lastActivity = _getUtcNow();
                _pendingProbe = null;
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
                _pendingProbe = null;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _expected = false;
            _pendingProbe = null;
            _recoveryInProgress = false;
            _lastActivity = _getUtcNow();
        }
    }

    public void Check()
    {
        long? probe;
        lock (_gate)
        {
            if (!_expected || _recoveryInProgress || _getUtcNow() - _lastActivity < _staleAfter)
            {
                return;
            }

            _recoveryInProgress = true;
            _lastActivity = _getUtcNow();
            probe = _pendingProbe.HasValue ? null : ++_nextProbe;
            _pendingProbe = probe;
        }

        try
        {
            if (probe is long id)
            {
                _requestFrame(id);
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

using System;
using System.Threading.Tasks;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

/// <summary>
/// Delivers snapshots to a presentation surface using latest-wins semantics.
/// The producer may run continuously while the surface is hidden; only the
/// newest snapshot is retained until the surface is ready and visible.
/// </summary>
public sealed class LatestWinsSnapshotPublisher<T>
{
    private readonly Func<T, Task> _publishAsync;
    private readonly Action<Exception>? _publishFailed;
    private readonly TimeSpan? _publishTimeout;
    private readonly Action<Action>? _dispatch;
    private readonly object _gate = new();
    private T? _latestSnapshot;
    private bool _hasLatestSnapshot;
    private bool _presentationVisible;
    private bool _browserReady;
    private bool _publishInFlight;
    private long _generation;
    private long _latestVersion;
    private long _publishedVersion;

    public LatestWinsSnapshotPublisher(
        Func<T, Task> publishAsync,
        Action<Exception>? publishFailed = null,
        TimeSpan? publishTimeout = null,
        Action<Action>? dispatch = null)
    {
        _publishAsync = publishAsync ?? throw new ArgumentNullException(nameof(publishAsync));
        _publishFailed = publishFailed;
        if (publishTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(publishTimeout),
                publishTimeout,
                "The publish timeout must be positive.");
        }

        _publishTimeout = publishTimeout;
        _dispatch = dispatch;
    }

    public T? LatestSnapshot
    {
        get
        {
            lock (_gate)
            {
                return _hasLatestSnapshot ? _latestSnapshot : default;
            }
        }
    }

    public bool HasPendingSnapshot
    {
        get
        {
            lock (_gate)
            {
                return _hasLatestSnapshot && _latestVersion > _publishedVersion;
            }
        }
    }

    /// <summary>
    /// Starts a new browser/document session. The latest snapshot is kept so
    /// it can be replayed after navigation or WebView recreation. Any publish
    /// still running against the old surface is isolated by the generation.
    /// </summary>
    public void BeginPresentationSession()
    {
        lock (_gate)
        {
            _generation++;
            _browserReady = false;
            _presentationVisible = false;
            _publishInFlight = false;
            _publishedVersion = 0;
        }
    }

    public void SetBrowserReady(bool ready)
    {
        PublishWork? work = null;
        lock (_gate)
        {
            if (!ready)
            {
                if (_browserReady)
                {
                    _generation++;
                    _publishInFlight = false;
                    _publishedVersion = 0;
                }

                _browserReady = false;
            }
            else
            {
                _browserReady = true;
                work = TakeNextWorkLocked();
            }
        }

        Start(work);
    }

    public void SetPresentationVisible(bool visible)
    {
        PublishWork? work = null;
        lock (_gate)
        {
            _presentationVisible = visible;
            if (visible)
            {
                work = TakeNextWorkLocked();
            }
        }

        Start(work);
    }

    public void Submit(T snapshot)
    {
        PublishWork? work = null;
        lock (_gate)
        {
            _latestSnapshot = snapshot;
            _hasLatestSnapshot = true;
            _latestVersion++;
            work = TakeNextWorkLocked();
        }

        Start(work);
    }

    private PublishWork? TakeNextWorkLocked()
    {
        if (!_presentationVisible || !_browserReady || _publishInFlight || !_hasLatestSnapshot ||
            _latestVersion <= _publishedVersion)
        {
            return null;
        }

        _publishInFlight = true;
        return new PublishWork(_latestSnapshot!, _generation, _latestVersion);
    }

    private void Start(PublishWork? work)
    {
        if (work is null)
        {
            return;
        }

        if (_dispatch is null)
        {
            _ = PublishCoreAsync(work);
        }
        else
        {
            _dispatch(() => _ = PublishCoreAsync(work));
        }
    }

    private async Task PublishCoreAsync(PublishWork work)
    {
        // Navigation and visibility can change while this work is in the UI queue.
        // Check on the target thread, immediately before touching its document.
        lock (_gate)
        {
            if (work.Generation != _generation)
            {
                return;
            }
            if (!_presentationVisible)
            {
                _publishInFlight = false;
                return;
            }
            if (_latestVersion != work.Version)
            {
                work = new PublishWork(_latestSnapshot!, _generation, _latestVersion);
            }
        }

        Exception? failure = null;
        try
        {
            Task publishTask = _publishAsync(work.Snapshot);
            if (_publishTimeout is { } timeout)
            {
                await publishTask.WaitAsync(timeout).ConfigureAwait(_dispatch is not null);
            }
            else
            {
                await publishTask.ConfigureAwait(_dispatch is not null);
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        PublishWork? next = null;
        lock (_gate)
        {
            // A new browser/document session owns the state now. The old
            // completion must not clear its in-flight flag or publish into it.
            if (work.Generation != _generation)
            {
                return;
            }

            _publishInFlight = false;
            if (failure is null)
            {
                _publishedVersion = Math.Max(_publishedVersion, work.Version);
                next = TakeNextWorkLocked();
            }
            else if (_latestVersion > work.Version)
            {
                // A newer frame arrived while the old call failed. It is safe
                // and useful to continue with that newest frame immediately.
                next = TakeNextWorkLocked();
            }
        }

        if (failure is not null)
        {
            try
            {
                _publishFailed?.Invoke(failure);
            }
            catch
            {
                // Diagnostics must never break the coalescer's recovery path.
            }
        }
        Start(next);
    }

    private sealed record PublishWork(T Snapshot, long Generation, long Version);
}

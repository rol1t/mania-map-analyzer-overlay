using System;
using System.Reflection;
using Avalonia.Platform;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

/// <summary>
/// Observes the frame-request heartbeat exposed by the experimental Windows
/// offscreen WebView adapter. Avalonia.Controls.WebView 11.4.1 does not expose
/// this event through its public platform-handle interface, so the adapter
/// event is accessed defensively and only for the known composition handle.
/// </summary>
public sealed class OffscreenWebViewFrameObserver : IDisposable
{
    private const string CompositionHandleDescriptor = "Windows.UI.Composition.ContainerVisual";
    private readonly Action _frameObserved;
    private readonly Action<Exception>? _observerFailed;
    private readonly Action _handler;
    private object? _adapter;
    private MethodInfo? _removeMethod;
    private Action? _requestNextFrame;

    public OffscreenWebViewFrameObserver(
        Action frameObserved,
        Action<Exception>? observerFailed = null)
    {
        _frameObserved = frameObserved ?? throw new ArgumentNullException(nameof(frameObserved));
        _observerFailed = observerFailed;
        _handler = OnFrameRequested;
    }

    public bool IsAttached => _adapter is not null;

    public bool Attach(IPlatformHandle? platformHandle)
    {
        Detach();
        if (platformHandle is null ||
            !string.Equals(
                platformHandle.HandleDescriptor,
                CompositionHandleDescriptor,
                StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var eventInfo = platformHandle.GetType().GetEvent(
                "DrawRequested",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var addMethod = eventInfo?.GetAddMethod(nonPublic: true);
            var removeMethod = eventInfo?.GetRemoveMethod(nonPublic: true);
            if (eventInfo?.EventHandlerType != typeof(Action) || addMethod is null || removeMethod is null)
            {
                return false;
            }

            addMethod.Invoke(platformHandle, [_handler]);
            _adapter = platformHandle;
            _removeMethod = removeMethod;
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
            return false;
        }
        try
        {
            // WebView 11.4.1 exits UpdateWriteableBitmap after a 100 ms GPU timeout
            // without registering another commit. Resume its existing render loop.
            var loop = platformHandle.GetType().GetField("_commitAsyncLoopHandler",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(platformHandle);
            _requestNextFrame = loop?.GetType().GetMethod("RegisterNext", Type.EmptyTypes)?.CreateDelegate<Action>(loop);
        }
        catch (Exception exception) when (exception is ArgumentException or MemberAccessException or AmbiguousMatchException)
        {
            // Keep observing frames so the watchdog can still replace an unresponsive surface.
            ReportFailure(exception);
        }
        return true;
    }

    public void RequestNextFrame() => _requestNextFrame?.Invoke();

    public void Detach(IPlatformHandle? expectedAdapter = null)
    {
        if (_adapter is null ||
            (expectedAdapter is not null && !ReferenceEquals(expectedAdapter, _adapter)))
        {
            return;
        }

        try
        {
            _removeMethod?.Invoke(_adapter, [_handler]);
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
        }
        finally
        {
            _adapter = null;
            _removeMethod = null;
            _requestNextFrame = null;
        }
    }

    public void Dispose()
    {
        Detach();
        GC.SuppressFinalize(this);
    }

    private void OnFrameRequested() => _frameObserved();

    private void ReportFailure(Exception exception)
    {
        try
        {
            _observerFailed?.Invoke(exception);
        }
        catch
        {
            // Diagnostics must not break WebView adapter creation/destruction.
        }
    }
}

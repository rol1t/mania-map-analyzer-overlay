using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal sealed class MacOverlayWindowController(Window window) : IOverlayWindow
{
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
    private nuint? _normalCollectionBehavior;
    private MacSpaceObserver? _spaces;
    private bool _requestedVisible;
    private bool _normalClickThrough;

    public bool IsMinimized => false;

    public bool IsVisible => ReadWindowFlag("isVisible");

    internal bool IsClickThrough => ReadWindowFlag("ignoresMouseEvents");

    public void Enter()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_normalCollectionBehavior is not null)
        {
            return;
        }

        var handle = RequireWindow();
        var behavior = ReadValue(handle, Selector("collectionBehavior"));
        _normalCollectionBehavior = behavior;
        _normalClickThrough = ReadFlag(handle, Selector("ignoresMouseEvents"));
        _requestedVisible = IsVisible;
        SetValue(handle, Selector("setCollectionBehavior:"), MacOverlayCollectionBehavior.ForOverlay(behavior, OperatingSystem.IsMacOSVersionAtLeast(13)));
        try
        {
            _spaces = new MacSpaceObserver(OnSpaceChanged);
        }
        catch (InvalidOperationException exception)
        {
            AppLogger.Warning("Observing macOS Spaces", "The overlay will keep its configured window behavior.", exception);
        }
        LogVisibility(handle, "entered");
    }

    public void SetClickThrough(bool enabled) => SetFlag(RequireWindow(), Selector("setIgnoresMouseEvents:"), enabled);

    public void SetVisible(bool visible)
    {
        var handle = RequireWindow();
        _requestedVisible = visible;
        if (visible)
        {
            Send(handle, Selector("orderFrontRegardless"));
        }
        else
        {
            SetValue(handle, Selector("orderOut:"), 0);
        }
        LogVisibility(handle, "visibility changed");
    }

    public void Leave(bool restoreWindow)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_normalCollectionBehavior is not { } behavior)
        {
            return;
        }

        _normalCollectionBehavior = null;
        _requestedVisible = false;
        _spaces?.Dispose();
        _spaces = null;
        if (!restoreWindow)
        {
            return;
        }
        var handle = GetWindow();
        if (handle == 0)
        {
            return;
        }

        SetFlag(handle, Selector("setIgnoresMouseEvents:"), _normalClickThrough);
        SetValue(handle, Selector("setCollectionBehavior:"), behavior);
    }

    private void OnSpaceChanged()
    {
        var handle = GetWindow();
        if (_normalCollectionBehavior is null || handle == 0)
        {
            return;
        }

        if (_requestedVisible)
        {
            Send(handle, Selector("orderFrontRegardless"));
        }
        LogVisibility(handle, "Space changed");
    }

    private void LogVisibility(nint handle, string operation)
    {
        var visible = ReadFlag(handle, Selector("isVisible"));
        var active = ReadFlag(handle, Selector("isOnActiveSpace"));
        var occlusion = ReadValue(handle, Selector("occlusionState"));
        var behavior = ReadValue(handle, Selector("collectionBehavior"));
        var level = ReadSignedValue(handle, Selector("level"));
        var clickThrough = ReadFlag(handle, Selector("ignoresMouseEvents"));
        var scale = window.Screens.ScreenFromWindow(window)?.Scaling;
        AppLogger.Debug("macOS overlay", $"{operation}; requested={_requestedVisible}; visible={visible}; activeSpace={active}; occlusion={occlusion}; behavior={behavior}; level={level}; clickThrough={clickThrough}; opacity={window.Opacity}; scale={scale}.");
    }

    private nint RequireWindow()
    {
        var handle = GetWindow();
        return handle != 0 ? handle : throw new InvalidOperationException("The macOS overlay window is unavailable.");
    }

    private nint GetWindow()
    {
        Dispatcher.UIThread.VerifyAccess();
        return window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle ? handle.Handle : 0;
    }

    private bool ReadWindowFlag(string name)
    {
        var handle = GetWindow();
        return handle != 0 && ReadFlag(handle, Selector(name));
    }

    [DllImport(ObjectiveC, EntryPoint = "sel_registerName")]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern void Send(nint receiver, nint selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool ReadFlag(nint receiver, nint selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern void SetFlag(nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern nuint ReadValue(nint receiver, nint selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern nint ReadSignedValue(nint receiver, nint selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern void SetValue(nint receiver, nint selector, nuint value);
}

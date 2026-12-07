using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Application;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal sealed class MacOverlayWindowController(Window window) : IOverlayWindow
{
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
    private const nuint CanJoinAllSpaces = 1 << 0;
    private const nuint MoveToActiveSpace = 1 << 1;
    private const nuint FullScreenPrimary = 1 << 7;
    private const nuint FullScreenAuxiliary = 1 << 8;
    private nuint? _normalCollectionBehavior;

    public bool IsMinimized => false;

    public bool IsVisible => ReadWindowFlag("isVisible");

    internal bool IsClickThrough => ReadWindowFlag("ignoresMouseEvents");

    public void Enter()
    {
        var handle = RequireWindow();
        var behavior = ReadValue(handle, Selector("collectionBehavior"));
        _normalCollectionBehavior = behavior;
        behavior &= ~(MoveToActiveSpace | FullScreenPrimary);
        SetValue(handle, Selector("setCollectionBehavior:"), behavior | CanJoinAllSpaces | FullScreenAuxiliary);
    }

    public void SetClickThrough(bool enabled) => SetFlag(RequireWindow(), Selector("setIgnoresMouseEvents:"), enabled);

    public void SetVisible(bool visible)
    {
        var handle = RequireWindow();
        if (visible)
        {
            Send(handle, Selector("orderFrontRegardless"));
        }
        else
        {
            SetValue(handle, Selector("orderOut:"), 0);
        }
    }

    public void Leave()
    {
        if (_normalCollectionBehavior is not { } behavior)
        {
            return;
        }

        _normalCollectionBehavior = null;
        var handle = RequireWindow();
        SetFlag(handle, Selector("setIgnoresMouseEvents:"), false);
        SetValue(handle, Selector("setCollectionBehavior:"), behavior);
    }

    private nint RequireWindow()
    {
        var handle = GetWindow();
        return handle != 0 ? handle : throw new InvalidOperationException("The macOS overlay window is unavailable.");
    }

    private nint GetWindow() => window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle ? handle.Handle : 0;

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
    private static extern void SetValue(nint receiver, nint selector, nuint value);
}

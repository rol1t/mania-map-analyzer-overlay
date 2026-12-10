using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal sealed class MacOverlayHotkeys(Action toggleInput, Action exit) : IDisposable
{
    private const string Hitoolbox = "/System/Library/Frameworks/Carbon.framework/Frameworks/HIToolbox.framework/HIToolbox";
    private const uint KeyboardClass = 0x6B657962; // keyb
    private const uint HotKeyReleased = 6;
    private const uint DirectObject = 0x2D2D2D2D; // ----
    private const uint HotKeyIdType = 0x686B6964; // hkid
    private const uint Signature = 0x4D4D414F; // MMAO
    private const uint ShiftAndControl = (1 << 9) | (1 << 12);
    private const uint F9 = 101;
    private const uint F10 = 109;
    private const int EventNotHandled = -9874;
    // Carbon keeps the native function pointer when handler removal fails.
    private static readonly List<EventHandlerCallback> _unremovedCallbacks = [];
    private EventHandlerCallback? _callback;
    private nint _handler;
    private nint _toggleHotkey;
    private nint _exitHotkey;
    private bool _disposed;

    public bool TryRegister()
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_handler != 0)
        {
            return true;
        }

        _callback ??= HandleHotKey;
        try
        {
            var target = GetEventDispatcherTarget();
            var type = new EventType(KeyboardClass, HotKeyReleased);
            var status = InstallEventHandler(target, _callback, 1, in type, 0, out _handler);
            if (status == 0)
            {
                status = RegisterEventHotKey(F9, ShiftAndControl, new HotKeyId(Signature, F9), target, 0, out _toggleHotkey);
            }

            if (status == 0)
            {
                status = RegisterEventHotKey(F10, ShiftAndControl, new HotKeyId(Signature, F10), target, 0, out _exitHotkey);
            }

            if (status == 0)
            {
                return true;
            }

            AppLogger.Warning("Registering macOS overlay shortcuts", $"HIToolbox returned {status}. The Dock menu is available.");
            Dispose();
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLogger.Warning("Registering macOS overlay shortcuts", "The Dock menu is available.", exception);
            Dispose();
        }

        return false;
    }

    private int HandleHotKey(nint handler, nint carbonEvent, nint userData)
    {
        if (_disposed || GetEventParameter(carbonEvent, DirectObject, HotKeyIdType, 0, 8, 0, out var id) != 0 || id.Signature != Signature)
        {
            return EventNotHandled;
        }

        switch (id.Id)
        {
            case F9:
                PostIfRegistered(toggleInput);
                return 0;
            case F10:
                PostIfRegistered(exit);
                return 0;
            default:
                return EventNotHandled;
        }
    }

    private void PostIfRegistered(Action action) => Dispatcher.UIThread.Post(() =>
    {
        if (!_disposed)
        {
            action();
        }
    });

    public void Dispose()
    {
        Dispatcher.UIThread.VerifyAccess();
        _disposed = true;
        if (_toggleHotkey != 0)
        {
            LogReleaseFailure(UnregisterEventHotKey(_toggleHotkey));
            _toggleHotkey = 0;
        }

        if (_exitHotkey != 0)
        {
            LogReleaseFailure(UnregisterEventHotKey(_exitHotkey));
            _exitHotkey = 0;
        }

        if (_handler != 0)
        {
            var status = RemoveEventHandler(_handler);
            LogReleaseFailure(status);
            if (status != 0 && _callback is { } callback)
            {
                _unremovedCallbacks.Add(callback);
            }
            _handler = 0;
        }
    }

    private static void LogReleaseFailure(int status)
    {
        if (status != 0)
        {
            AppLogger.Warning("Removing macOS overlay shortcuts", $"HIToolbox returned {status}.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct HotKeyId(uint Signature, uint Id);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct EventType(uint Class, uint Kind);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EventHandlerCallback(nint handler, nint carbonEvent, nint userData);

    [DllImport(Hitoolbox)]
    private static extern nint GetEventDispatcherTarget();

    [DllImport(Hitoolbox)]
    private static extern int InstallEventHandler(
        nint target, EventHandlerCallback callback, uint eventCount, in EventType types, nint userData, out nint handler);

    [DllImport(Hitoolbox)]
    private static extern int RemoveEventHandler(nint handler);

    [DllImport(Hitoolbox)]
    private static extern int RegisterEventHotKey(uint key, uint modifiers, HotKeyId id, nint target, uint options, out nint hotkey);

    [DllImport(Hitoolbox)]
    private static extern int UnregisterEventHotKey(nint hotkey);

    [DllImport(Hitoolbox)]
    private static extern int GetEventParameter(
        nint carbonEvent, uint name, uint type, nint actualType, uint capacity, nint actualSize, out HotKeyId id);
}

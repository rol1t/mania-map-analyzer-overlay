using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal sealed class MacSpaceObserver : IDisposable
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private static readonly ConcurrentDictionary<nint, MacSpaceObserver> _observers = new();
    private static readonly NotificationHandler _notification = OnNotification;
    private static nint _observerClass;
    private readonly Action _spaceChanged;
    private readonly nint _center;
    private nint _observer;

    internal MacSpaceObserver(Action spaceChanged)
    {
        Dispatcher.UIThread.VerifyAccess();
        _spaceChanged = spaceChanged;
        _center = Send(Send(GetClass("NSWorkspace"), Selector("sharedWorkspace")), Selector("notificationCenter"));
        var callback = Selector("maniaActiveSpaceChanged:");
        if (_observerClass == 0)
        {
            var type = AllocateClass(GetClass("NSObject"), "ManiaMapAnalyzerSpaceObserver", 0);
            if (type == 0 || !AddMethod(type, callback, Marshal.GetFunctionPointerForDelegate(_notification), "v@:@"))
            {
                if (type != 0)
                {
                    DisposeClass(type);
                }
                throw new InvalidOperationException("Could not register the macOS Space observer class.");
            }

            RegisterClass(type);
            _observerClass = type;
        }

        _observer = Send(Send(_observerClass, Selector("alloc")), Selector("init"));
        var notification = SendString(GetClass("NSString"), Selector("stringWithUTF8String:"), "NSWorkspaceActiveSpaceDidChangeNotification");
        if (_observer == 0 || !_observers.TryAdd(_observer, this))
        {
            throw new InvalidOperationException("Could not create the macOS Space observer.");
        }
        AddObserver(_center, Selector("addObserver:selector:name:object:"), _observer, callback, notification, 0);
    }

    private static void OnNotification(nint receiver, nint selector, nint notification)
    {
        if (_observers.TryGetValue(receiver, out var listener))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (listener._observer != 0)
                {
                    listener._spaceChanged();
                }
            });
        }
    }

    public void Dispose()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_observer != 0)
        {
            _observers.TryRemove(_observer, out _);
            SendVoid(_center, Selector("removeObserver:"), _observer);
            SendVoid(_observer, Selector("release"));
            _observer = 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void NotificationHandler(nint receiver, nint selector, nint notification);

    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "objc_allocateClassPair")]
    private static extern nint AllocateClass(nint parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nuint extraBytes);

    [DllImport(ObjC, EntryPoint = "class_addMethod")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool AddMethod(nint type, nint selector, nint callback, [MarshalAs(UnmanagedType.LPUTF8Str)] string signature);

    [DllImport(ObjC, EntryPoint = "objc_registerClassPair")]
    private static extern void RegisterClass(nint type);

    [DllImport(ObjC, EntryPoint = "objc_disposeClassPair")]
    private static extern void DisposeClass(nint type);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendString(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector, nint value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void AddObserver(nint center, nint selector, nint observer, nint callback, nint name, nint sender);
}

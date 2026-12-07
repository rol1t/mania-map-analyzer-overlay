using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal static class MacManiaTrackerKeychain
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string SecurityFramework = "/System/Library/Frameworks/Security.framework/Security";
    private const string Service = "com.github.rol1t.maniamapanalyzeroverlay.mania-tracker";
    private const string Account = "api-key";
    private const uint Utf8 = 0x08000100;
    private const int NotFound = -25300;
    private const int Duplicate = -25299;

    public static string? Read(string service = Service)
    {
        using var query = CreateQuery(service);
        Set(query, Symbols.ReturnData, Symbols.True);
        var status = SecItemCopyMatching(query.Value, out var data);
        if (status == NotFound)
        {
            return null;
        }

        EnsureSuccess(status);
        using var result = new CfObject(data);
        var length = CFDataGetLength(result.Value);
        if (length is <= 0 or > 1024)
        {
            throw new InvalidOperationException("The Keychain value has an invalid length.");
        }

        return Marshal.PtrToStringUTF8(CFDataGetBytePtr(result.Value), (int)length);
    }

    public static void Save(string key, string service = Service)
    {
        var bytes = Encoding.UTF8.GetBytes(key);
        try
        {
            using var data = new CfObject(CFDataCreate(IntPtr.Zero, bytes, bytes.Length));
            using var query = CreateQuery(service);
            using var changes = Dictionary();
            Set(changes, Symbols.ValueData, data.Value);
            var status = SecItemUpdate(query.Value, changes.Value);
            if (status == NotFound)
            {
                using var item = CreateQuery(service);
                Set(item, Symbols.ValueData, data.Value);
                status = SecItemAdd(item.Value, IntPtr.Zero);
                if (status == Duplicate)
                {
                    status = SecItemUpdate(query.Value, changes.Value);
                }
            }

            EnsureSuccess(status);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static CfObject CreateQuery(string serviceName)
    {
        using var service = new CfObject(CFStringCreateWithCString(IntPtr.Zero, serviceName, Utf8));
        using var account = new CfObject(CFStringCreateWithCString(IntPtr.Zero, Account, Utf8));
        var query = Dictionary();
        Set(query, Symbols.Class, Symbols.GenericPassword);
        Set(query, Symbols.Service, service.Value);
        Set(query, Symbols.Account, account.Value);
        return query;
    }

    private static CfObject Dictionary() =>
        new(CFDictionaryCreateMutable(IntPtr.Zero, 0, Symbols.KeyCallbacks, Symbols.ValueCallbacks));

    private static void Set(CfObject dictionary, IntPtr key, IntPtr value) =>
        CFDictionarySetValue(dictionary.Value, key, value);

    private static void EnsureSuccess(int status)
    {
        if (status != 0)
        {
            throw new InvalidOperationException(FormattableString.Invariant($"macOS Keychain returned OSStatus {status}."));
        }
    }

    private sealed class CfObject(IntPtr value) : IDisposable
    {
        public IntPtr Value { get; } = value != IntPtr.Zero ? value : throw new InvalidOperationException("Core Foundation allocation failed.");

        public void Dispose() => CFRelease(Value);
    }

    private static class Symbols
    {
        private static readonly IntPtr _cf = NativeLibrary.Load(CoreFoundation);
        private static readonly IntPtr _security = NativeLibrary.Load(SecurityFramework);

        internal static readonly IntPtr Class = Security("kSecClass");
        internal static readonly IntPtr GenericPassword = Security("kSecClassGenericPassword");
        internal static readonly IntPtr Service = Security("kSecAttrService");
        internal static readonly IntPtr Account = Security("kSecAttrAccount");
        internal static readonly IntPtr ReturnData = Security("kSecReturnData");
        internal static readonly IntPtr ValueData = Security("kSecValueData");
        internal static readonly IntPtr True = Marshal.ReadIntPtr(NativeLibrary.GetExport(_cf, "kCFBooleanTrue"));
        internal static readonly IntPtr KeyCallbacks = NativeLibrary.GetExport(_cf, "kCFTypeDictionaryKeyCallBacks");
        internal static readonly IntPtr ValueCallbacks = NativeLibrary.GetExport(_cf, "kCFTypeDictionaryValueCallBacks");

        private static IntPtr Security(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(_security, name));
    }

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [DllImport(CoreFoundation)]
    private static extern nint CFDataGetLength(IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallbacks, IntPtr valueCallbacks);

    [DllImport(CoreFoundation)]
    private static extern void CFDictionarySetValue(IntPtr dictionary, IntPtr key, IntPtr value);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr value);

    [DllImport(SecurityFramework)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(SecurityFramework)]
    private static extern int SecItemUpdate(IntPtr query, IntPtr attributes);

    [DllImport(SecurityFramework)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr result);
}

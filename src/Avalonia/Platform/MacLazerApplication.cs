using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

[SupportedOSPlatform("macos")]
internal static class MacLazerApplication
{
    internal const string BundleIdentifier = "sh.ppy.osu.lazer";
    private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";

    public static string? FindExecutable(string? savedExecutable)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            if (File.Exists(savedExecutable))
            {
                var macOsDirectory = Path.GetDirectoryName(savedExecutable);
                var contents = Path.GetDirectoryName(macOsDirectory);
                var executable = ReadExecutable(Path.GetDirectoryName(contents));
                if (executable is not null)
                {
                    return executable;
                }
            }

            var workspace = Send(objc_getClass("NSWorkspace"), Selector("sharedWorkspace"));
            var registeredUrl = Send(workspace, Selector("URLForApplicationWithBundleIdentifier:"), NativeString(BundleIdentifier));
            var registeredPath = ReadString(Send(registeredUrl, Selector("path")));
            var userApplications = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications");
            return ReadExecutable(registeredPath) ?? ReadExecutable("/Applications/osu!.app") ??
                ReadExecutable(Path.Combine(userApplications, "osu!.app")) ?? ReadExecutable("/Applications/osu.app") ??
                ReadExecutable(Path.Combine(userApplications, "osu.app"));
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    public static string? FindInDirectory(string directory)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            if (string.Equals(Path.GetExtension(Path.TrimEndingDirectorySeparator(directory)), ".app", StringComparison.OrdinalIgnoreCase))
            {
                return ReadExecutable(directory);
            }

            foreach (var bundle in Directory.EnumerateDirectories(directory, "*.app"))
            {
                var executable = ReadExecutable(bundle);
                if (executable is not null)
                {
                    return executable;
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Finding osu!lazer in the selected folder", "Could not read the folder.", exception);
            return null;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static string? ReadExecutable(string? directory)
    {
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var bundle = Send(objc_getClass("NSBundle"), Selector("bundleWithPath:"), NativeString(directory));
        var id = ReadString(Send(bundle, Selector("bundleIdentifier")));
        if (!string.Equals(id, BundleIdentifier, StringComparison.Ordinal))
        {
            return null;
        }

        var executable = ReadString(Send(bundle, Selector("executablePath")));
        return File.Exists(executable) ? executable : null;
    }

    private static string? ReadString(nint value) => Marshal.PtrToStringUTF8(Send(value, Selector("UTF8String")));

    private static nint NativeString(string value) =>
        SendUtf8(objc_getClass("NSString"), Selector("stringWithUTF8String:"), value);

    [DllImport(ObjectiveC)]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport(ObjectiveC)]
    private static extern void objc_autoreleasePoolPop(nint pool);

    [DllImport(ObjectiveC)]
    private static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjectiveC, EntryPoint = "sel_registerName")]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
    private static extern nint SendUtf8(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string argument);
}

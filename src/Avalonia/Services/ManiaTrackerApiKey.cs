using System.ComponentModel;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class ManiaTrackerApiKey
{
    internal const string DeveloperPage = "https://mania-tracker.com/developers#api-keys";
    private const string WindowsTarget = "Mania Map Analyzer Overlay/ManiaTracker API";

    public static bool SupportsStorage => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    public static string? Read()
    {
        try
        {
            var saved = OperatingSystem.IsMacOS() ? MacManiaTrackerKeychain.Read()
                : OperatingSystem.IsWindows() ? WindowsCredentialStore.Read(WindowsTarget) : null;
            if (Normalize(saved) is { } key)
            {
                return key;
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            AppLogger.Warning("Reading the Mania Tracker key", "Could not access the system credential store.", exception);
        }

        return Environment.GetEnvironmentVariable("MANIA_TRACKER_KEY");
    }

    public static Task SaveAsync(string key) => Task.Run(() =>
    {
        if (OperatingSystem.IsMacOS())
        {
            MacManiaTrackerKeychain.Save(key);
        }
        else if (OperatingSystem.IsWindows())
        {
            WindowsCredentialStore.Save(WindowsTarget, key);
        }
        else
        {
            throw new PlatformNotSupportedException();
        }
    });

    public static string? Normalize(string? input)
    {
        var key = input?.Trim();
        return key is { Length: > 3 and <= 1024 } && key.StartsWith("mt_", StringComparison.Ordinal) &&
            key.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '~' or '+' or '/' or '=')
            ? key
            : null;
    }

    public static bool IsStorageError(Exception exception) =>
        exception is InvalidOperationException or Win32Exception or TypeInitializationException or
            DllNotFoundException or EntryPointNotFoundException;
}

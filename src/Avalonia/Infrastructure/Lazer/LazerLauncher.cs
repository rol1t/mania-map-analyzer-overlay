using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

internal static class LazerLauncher
{
    private static readonly Version _minimumVersion = new(2026, 1115, 0);

    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    internal static string DefaultWindowsExecutable => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osulazer", "current", "osu!.exe");

    public static string? FindExecutable(string? savedPath)
    {
        if (OperatingSystem.IsWindows())
        {
            if (IsWindowsLazer(savedPath))
            {
                return savedPath;
            }

            return File.Exists(DefaultWindowsExecutable) ? DefaultWindowsExecutable : null;
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacLazerApplication.FindExecutable(savedPath);
        }

        return null;
    }

    public static bool IsWindowsLazer(string? path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) ||
            !string.Equals(Path.GetFileName(path), "osu!.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            return false;
        }

        var info = FileVersionInfo.GetVersionInfo(path);
        return info.ProductName?.Contains("lazer", StringComparison.OrdinalIgnoreCase) == true ||
            info.ProductVersion?.Contains("-lazer", StringComparison.OrdinalIgnoreCase) == true;
    }

    public static bool IsRunning(string executable)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
        var found = false;
        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    if (OperatingSystem.IsMacOS() ||
                        string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase) ||
                        IsWindowsLazer(process.MainModule?.FileName))
                    {
                        found = true;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException)
                {
                    AppLogger.Debug("Checking whether osu!lazer is running", exception.Message);
                }
            }
        }

        return found;
    }

    public static bool RequiresUpdate(string executable)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var version = FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        var number = version?.Split('-', '+')[0];
        return Version.TryParse(number, out var installed) && installed.Major >= 2000 && installed < _minimumVersion;
    }

    public static void Start(string executable)
    {
        using var process = Process.Start(CreateStartInfo(executable, LazerBeatmapFeed.GetPort()))
            ?? throw new InvalidOperationException("osu!lazer did not start.");
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, int port)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty
        };
        start.Environment["OSU_WEBSOCKET_SERVER"] = "1";
        start.Environment[LazerBeatmapFeed.PortVariable] = port.ToString(CultureInfo.InvariantCulture);
        start.Environment.Remove("MANIA_TRACKER_KEY");
        return start;
    }
}

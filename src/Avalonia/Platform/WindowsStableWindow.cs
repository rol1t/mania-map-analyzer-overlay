using System.ComponentModel;
using System.Diagnostics;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal sealed record WindowsStableWindow(string Root, string? Title, int ProcessId, bool IsOnlyStable = true)
{
    internal static WindowsStableWindow? Read(string? requiredRoot = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        WindowsStableWindow? active = null;
        var installations = 0;
        foreach (var process in Process.GetProcessesByName("osu!"))
        {
            using (process)
            {
                try
                {
                    var executable = process.MainModule?.FileName;
                    if (Path.GetDirectoryName(executable) is { } root &&
                        string.Equals(Path.GetFileName(executable), "osu!.exe", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(Path.Combine(root, "osu!.db")))
                    {
                        installations++;
                        if (process.MainWindowHandle == IntPtr.Zero || !string.IsNullOrWhiteSpace(requiredRoot) &&
                            !string.Equals(root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(requiredRoot)), StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        var title = ChartTitle(root, executable, process.MainWindowTitle);
                        if (active is null || title is not null)
                        {
                            active = new(root, title, process.Id);
                        }
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
                {
                    AppLogger.Debug("Reading the osu!stable window", ex.Message);
                }
            }
        }
        return active is null ? null : active with
        {
            IsOnlyStable = installations == 1
        };
    }

    internal static string? ChartTitle(string libraryRoot, string? executable, string windowTitle)
    {
        // Lazer uses the same executable name and the same title format during gameplay.
        var stableExecutable = Path.GetFullPath(Path.Combine(libraryRoot, "osu!.exe"));
        var caption = windowTitle.AsSpan().Trim();
        if (!string.Equals(executable, stableExecutable, StringComparison.OrdinalIgnoreCase) ||
            !caption.StartsWith("osu!", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var suffix = caption[4..].TrimStart();
        if (suffix.IsEmpty || suffix[0] is not ('-' or '–' or '—'))
        {
            return null;
        }
        var chart = suffix[1..].Trim();
        return chart.EndsWith("]", StringComparison.Ordinal) && chart.Contains('[') ? chart.ToString() : null;
    }
}

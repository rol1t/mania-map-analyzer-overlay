using System.ComponentModel;
using System.Diagnostics;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal enum MapLaunchResult
{
    NotHandled,
    Launched,
    Failed
}

internal static class OsuMapLauncher
{
    internal static MapLaunchResult TryLaunchInActiveClient(int beatmapId, string? client)
    {
        if (beatmapId <= 0 || !OperatingSystem.IsWindows() || client is not ("stable" or "lazer"))
        {
            return MapLaunchResult.NotHandled;
        }

        var executable = client == "stable" ? FindStableExecutable() : FindLazerExecutable();
        if (executable is null)
        {
            AppLogger.Warning("Opening a beatmap in the active osu! client", $"The active {client} executable could not be found.");
            return MapLaunchResult.Failed;
        }

        try
        {
            using var process = Process.Start(CreateStartInfo(executable, beatmapId))
                ?? throw new InvalidOperationException("osu! did not accept the beatmap request.");
            return MapLaunchResult.Launched;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or Win32Exception or UnauthorizedAccessException)
        {
            AppLogger.Warning("Opening a beatmap in the active osu! client", exception.Message, exception);
            return MapLaunchResult.Failed;
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, int beatmapId)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty
        };
        start.ArgumentList.Add(CreateBeatmapUri(beatmapId));
        return start;
    }

    internal static string CreateBeatmapUri(int beatmapId) =>
        "osu://b/" + beatmapId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string? FindStableExecutable()
    {
        var window = WindowsStableWindow.Read();
        var executable = window is null ? null : Path.Combine(window.Root, "osu!.exe");
        return executable is not null && File.Exists(executable) ? executable : null;
    }

    private static string? FindLazerExecutable()
    {
        foreach (var process in Process.GetProcessesByName("osu!"))
        {
            using (process)
            {
                try
                {
                    var executable = process.MainModule?.FileName;
                    if (LazerLauncher.IsWindowsLazer(executable))
                    {
                        return executable;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
                {
                    AppLogger.Debug("Finding the active osu!lazer executable", exception.Message);
                }
            }
        }

        return null;
    }
}

using System.Diagnostics;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal static class LazerLaunchSetup
{
    internal const string Variable = "OSU_WEBSOCKET_SERVER";
    internal const string MacAgentLabel = "io.github.rol1t.mania-map-analyzer.lazer";
    internal const string LinuxEntryName = "io.github.rol1t.ManiaMapAnalyzer.Lazer.desktop";

    public static async Task EnableAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            Environment.SetEnvironmentVariable(Variable, "1", EnvironmentVariableTarget.User);
        }
        else if (OperatingSystem.IsMacOS())
        {
            await RunAsync("/bin/launchctl", "setenv", Variable, "1").ConfigureAwait(false);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            await WriteEntryAsync(Path.Combine(home, "Library", "LaunchAgents", MacAgentLabel + ".plist"), MacAgent).ConfigureAwait(false);
        }
        else if (OperatingSystem.IsLinux())
        {
            await RunAsync("flatpak", "info", "sh.ppy.osu").ConfigureAwait(false);
            await RunAsync("flatpak", "override", "--user", $"--env={Variable}=1", "sh.ppy.osu").ConfigureAwait(false);
        }
        else
        {
            throw new PlatformNotSupportedException();
        }
    }

    public static Task CreateLinuxShortcutAsync(string executable)
    {
        if (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(executable) || !File.Exists(executable))
        {
            throw new FileNotFoundException("Select the installed osu!lazer executable.", executable);
        }

        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if ((File.GetUnixFileMode(executable) & execute) == 0)
        {
            throw new IOException("The selected file needs execute permission (chmod +x).");
        }

        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (data is null || !Path.IsPathFullyQualified(data))
        {
            data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }
        return WriteEntryAsync(Path.Combine(data, "applications", LinuxEntryName), LinuxEntry(executable));
    }

    internal static string MacAgent => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <plist version="1.0"><dict>
          <key>Label</key><string>{MacAgentLabel}</string>
          <key>ProgramArguments</key>
          <array><string>/bin/launchctl</string><string>setenv</string><string>{Variable}</string><string>1</string></array>
          <key>RunAtLoad</key><true/>
        </dict></plist>
        """;

    internal static string LinuxEntry(string executable)
    {
        if (executable.Any(char.IsControl))
        {
            throw new ArgumentException("The executable path contains a control character.", nameof(executable));
        }

        // Exec quoting is decoded after desktop entry string escaping. %% is a literal percent.
        var argument = executable.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$")
            .Replace("`", "\\`").Replace("%", "%%").Replace("\\", "\\\\");
        return $"""
            [Desktop Entry]
            Type=Application
            Name=osu!lazer (Overlay)
            Exec=/usr/bin/env {Variable}=1 "{argument}"
            Icon=sh.ppy.osu
            Terminal=false
            Categories=Game;
            """ + "\n";
    }

    private static async Task WriteEntryAsync(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(temporary, content).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static async Task RunAsync(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {executable}.");
        var error = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(error, process.StandardOutput.ReadToEndAsync(), process.WaitForExitAsync()).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{executable} ({process.ExitCode}): {(await error.ConfigureAwait(false)).Trim()}");
        }
    }
}

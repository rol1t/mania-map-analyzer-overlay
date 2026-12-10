using System;
using System.IO;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

public static class AppPaths
{
    private static string? _resourceDirectory;
    private static string? _dataDirectory;

    public static string BaseDirectory => AppContext.BaseDirectory;
    public static string ResourceDirectory => _resourceDirectory ?? BaseDirectory;
    /// <summary>
    /// Mutable application data is deliberately kept outside the installation folder.
    /// This lets a normal (non-administrator) user edit settings and CSS even when the
    /// launcher was installed under Program Files or /Applications.
    /// </summary>
    public static string DataDirectory => _dataDirectory ?? Path.Combine(GetDataRoot(), "ManiaMapAnalyzerOverlay");

    public static string SettingsPath => Path.Combine(DataDirectory, "launcher-settings.json");
    public static string PlayMsdDirectory => Path.Combine(DataDirectory, "play-msd");
    public static string EffectiveAnalysisConfigurationPath => Path.Combine(DataDirectory, "analysis-configuration.json");
    public static string RuntimeDirectory => Path.Combine(DataDirectory, "runtime");
    public static string ToolsDirectory => Path.Combine(DataDirectory, "tools");

    internal static void UseDataDirectory(string directory)
    {
        _dataDirectory = Path.GetFullPath(directory);
    }

    internal static void UseResourceDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _resourceDirectory = Path.GetFullPath(directory);
    }

    private static string GetDataRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");
        }

        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgDataHome))
        {
            return xdgDataHome;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    }
}

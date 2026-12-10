using System;
using System.IO;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public LauncherSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
            {
                var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(AppPaths.SettingsPath), _options)
                    ?? new LauncherSettings();
                var needsSave = settings.DefaultWidgetVersion < 1;
                settings = Upgrade(settings);
                if (needsSave)
                {
                    try
                    {
                        Save(settings);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        AppLogger.Warning("Saving upgraded widget defaults", exception.Message, exception);
                    }
                }
                return settings;
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error("Loading launcher settings", exception);
        }

        return Upgrade(File.Exists(AppPaths.SettingsPath) ? new() : NewInstallation());
    }

    private static LauncherSettings Upgrade(LauncherSettings settings)
    {
        if (settings.DefaultWidgetVersion >= 1)
        {
            return settings;
        }

        if (string.IsNullOrWhiteSpace(settings.OverlayPresetId) || settings.OverlayPresetId is "default" or "companella")
        {
            settings.OverlayPresetId = OverlayPresetCatalog.DefaultPresetId;
            settings.OverlayLayoutMode = OverlayPresetCatalog.DefaultPresetId;
        }
        settings.DefaultWidgetVersion = 1;
        return settings;
    }

    internal static LauncherSettings NewInstallation() => new()
    {
        Setup = new()
        {
            ShowOnLaunch = true,
            AutomaticHistory = false
        }
    };

    public void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        var temporaryPath = AppPaths.SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, _options));
            File.Move(temporaryPath, AppPaths.SettingsPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}

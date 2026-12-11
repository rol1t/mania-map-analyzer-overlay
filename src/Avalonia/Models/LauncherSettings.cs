using System.Globalization;

namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public sealed class LauncherSettings
{
    public string AnalyzerProviderId { get; set; } = "mania-map-analyser";
    public string LazerExecutablePath { get; set; } = string.Empty;
    public string OfflineGame { get; set; } = "Lazer";
    public InitialSetup? Setup
    {
        get; set;
    }
    public InitialSetup? SetupDraft
    {
        get; set;
    }
    public PpRange? FarmRange
    {
        get; set;
    }
    internal PpRange CurrentFarmRange => FarmRange?.Normalize() ?? Setup?.EffectiveFarmRange() ?? PpRange.Default;
    public FarmTarget? FarmTarget
    {
        get; set;
    }
    internal FarmTarget CurrentFarmTarget => FarmTarget?.Normalize() ?? (FarmRange is { } range
        ? new(range.Normalize().Minimum, 97m) : Setup?.EffectiveFarmTarget() ?? new(100, 97m));
    public string ReplayPlayerName { get; set; } = string.Empty;
    public int OverlayX { get; set; } = -32000;
    public int OverlayY { get; set; } = -32000;
    public int OverlayWidth { get; set; } = 520;
    public int OverlayHeight { get; set; } = 650;
    public bool OverlayHintShown
    {
        get; set;
    }
    public int OverlayHintVersion
    {
        get; set;
    }
    public string OverlayLayoutMode { get; set; } = "map-card";
    public string OverlayPresetId { get; set; } = "map-card";
    public int DefaultWidgetVersion
    {
        get; set;
    }
    public bool UpdateWidgetOnHome
    {
        get; set;
    }
    public bool ShowHomeDifficultyChart { get; set; } = true;
    public bool ExcludeClearedWarmup
    {
        get; set;
    }
    public bool ExcludeClearedPass
    {
        get; set;
    }
    public int OverlayScalePercent { get; set; } = 100;
    public int OverlayOpacityPercent { get; set; } = 100;
    public string OverlayVisibilityPolicyOverride { get; set; } = string.Empty;
    public int CompanellaLayoutVersion { get; set; } = 3;
    public bool FullscreenOverlayEnabled
    {
        get; set;
    }
    public int FullscreenOverlayStyleVersion
    {
        get; set;
    }
    public string LauncherAccent { get; set; } = "rose";
    public HomePreset HomePreset { get; set; } = HomePreset.Balance;
    public Dictionary<string, HomeLayout> HomeLayouts { get; set; } = [];

    public HomeLayout CurrentHomeLayout()
    {
        if (HomeLayouts?.GetValueOrDefault(HomePreset.ToString()) is { } layout)
        {
            return layout with
            {
                Count = Math.Clamp(layout.Count, 1, 3)
            };
        }
        return HomeLayout.Default(HomePreset);
    }
    public string Language
    {
        get; set;
    } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";

    public LauncherSettings Clone() => new()
    {
        AnalyzerProviderId = AnalyzerProviderId,
        LazerExecutablePath = LazerExecutablePath,
        ReplayPlayerName = ReplayPlayerName,
        Setup = Setup,
        SetupDraft = SetupDraft,
        FarmRange = FarmRange,
        FarmTarget = FarmTarget,
        OfflineGame = OfflineGame,
        OverlayX = OverlayX,
        OverlayY = OverlayY,
        OverlayWidth = OverlayWidth,
        OverlayHeight = OverlayHeight,
        OverlayHintShown = OverlayHintShown,
        OverlayHintVersion = OverlayHintVersion,
        OverlayLayoutMode = OverlayLayoutMode,
        OverlayPresetId = OverlayPresetId,
        DefaultWidgetVersion = DefaultWidgetVersion,
        UpdateWidgetOnHome = UpdateWidgetOnHome,
        ShowHomeDifficultyChart = ShowHomeDifficultyChart,
        ExcludeClearedWarmup = ExcludeClearedWarmup,
        ExcludeClearedPass = ExcludeClearedPass,
        OverlayScalePercent = OverlayScalePercent,
        OverlayOpacityPercent = OverlayOpacityPercent,
        OverlayVisibilityPolicyOverride = OverlayVisibilityPolicyOverride,
        CompanellaLayoutVersion = CompanellaLayoutVersion,
        FullscreenOverlayEnabled = FullscreenOverlayEnabled,
        FullscreenOverlayStyleVersion = FullscreenOverlayStyleVersion,
        LauncherAccent = LauncherAccent,
        HomePreset = HomePreset,
        HomeLayouts = HomeLayouts is null ? [] : new(HomeLayouts),
        Language = Language
    };
}

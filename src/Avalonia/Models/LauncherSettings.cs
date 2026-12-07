using System.Globalization;

namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

public sealed class LauncherSettings
{
    public string AnalyzerProviderId { get; set; } = "mania-map-analyser";
    public bool UseManiaTracker
    {
        get; set;
    }
    public string LazerExecutablePath { get; set; } = string.Empty;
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
    public string OverlayLayoutMode { get; set; } = "companella";
    public string OverlayPresetId { get; set; } = "companella";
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
    public string Language
    {
        get; set;
    } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";

    internal bool UseManiaTrackerForPlatform(bool isMacOS) => isMacOS || UseManiaTracker;

    public LauncherSettings Clone() => new()
    {
        AnalyzerProviderId = AnalyzerProviderId,
        UseManiaTracker = UseManiaTracker,
        LazerExecutablePath = LazerExecutablePath,
        OverlayX = OverlayX,
        OverlayY = OverlayY,
        OverlayWidth = OverlayWidth,
        OverlayHeight = OverlayHeight,
        OverlayHintShown = OverlayHintShown,
        OverlayHintVersion = OverlayHintVersion,
        OverlayLayoutMode = OverlayLayoutMode,
        OverlayPresetId = OverlayPresetId,
        OverlayScalePercent = OverlayScalePercent,
        OverlayOpacityPercent = OverlayOpacityPercent,
        OverlayVisibilityPolicyOverride = OverlayVisibilityPolicyOverride,
        CompanellaLayoutVersion = CompanellaLayoutVersion,
        FullscreenOverlayEnabled = FullscreenOverlayEnabled,
        FullscreenOverlayStyleVersion = FullscreenOverlayStyleVersion,
        Language = Language
    };
}

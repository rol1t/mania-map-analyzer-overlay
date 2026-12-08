using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.RealtimeAnalysis;
using static ManiaMapAnalyzerOverlay.Avalonia.Services.OverlayPresetCatalog;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

/// <summary>
/// Composes a source-independent overlay host from a preset renderer and the
/// currently selected analyzer adapter package.
/// </summary>
public sealed class OverlayPresentationService
{
    private readonly OverlayPresetCatalog _presets;
    private readonly AnalyzerAdapterCatalog _analyzers;
    private readonly CustomWidgetSkins? _customSkins;

    public OverlayPresentationService()
        : this(new OverlayPresetCatalog(), new AnalyzerAdapterCatalog())
    {
    }

    public OverlayPresentationService(OverlayPresetCatalog presets, AnalyzerAdapterCatalog analyzers)
        : this(presets, analyzers, CustomWidgetSkins.IsEnabled ? new CustomWidgetSkins() : null)
    {
    }

    internal OverlayPresentationService(OverlayPresetCatalog presets, AnalyzerAdapterCatalog analyzers, CustomWidgetSkins? customSkins)
    {
        _presets = presets;
        _analyzers = analyzers;
        _customSkins = customSkins;
    }

    public PresentationScripts Build(LauncherSettings settings, bool overlayMode, long layoutId = 0, Size? viewportLimit = null,
        bool useManiaTracker = false) =>
        Build(settings, overlayMode, layoutId, viewportLimit, useManiaTracker, _customSkins?.Read(settings.OverlayPresetId)?.Css);

    internal PresentationScripts BuildCustomPreviewScripts() =>
        Build(new LauncherSettings(), false, 0, null, true, string.Empty);

    internal PresentationScripts BuildFolderSkin(LauncherSettings settings, FolderSkin skin, Uri url, bool overlayMode,
        long layoutId, Size? viewportLimit, bool useManiaTracker, string mountId)
    {
        var scalePercent = Math.Clamp(settings.OverlayScalePercent, 50, 180);
        var options = JsonSerializer.Serialize(new
        {
            name = skin.Name,
            requireFirstRender = skin.IsBuiltIn,
            mountId,
            width = skin.InitialSize?.Width ?? 480,
            height = skin.InitialSize?.Height ?? 260,
            url = url.AbsoluteUri,
            language = UiText.CurrentLanguage,
            overlayMode,
            useManiaTracker,
            scale = scalePercent / 100d,
            css = RequireRuntimeAsset("folder-skin-host.css") + Environment.NewLine + RequireRuntimeAsset("resize-handles.css")
        });
        var adapter = useManiaTracker ? null : _analyzers.Require(settings.AnalyzerProviderId);
        var setup = RequireRuntimeAsset("folder-skin-host.js").TrimEnd() + "(" + options + ");";
        var observer = BuildRuntimeScript(RequireRuntimeAsset("host.js"), RequireRuntimeAsset("pause-coach.js"),
            RequireRuntimeAsset("snapshot-stream.js") + "\nwindow.__overlaySnapshotStream.setRenderer(window.__overlayFolderSurface.publish);",
            string.Empty, adapter?.ReadBridgeScript() ?? string.Empty,
            "#folder-skin-host", overlayMode, layoutId, scalePercent, viewportLimit, PauseCoachOptions.Default, useManiaTracker);
        return new(setup, observer);
    }

    private PresentationScripts Build(LauncherSettings settings, bool overlayMode, long layoutId, Size? viewportLimit,
        bool useManiaTracker, string? customCss)
    {
        var layout = ResolveLayout(settings);
        var preset = _presets.Require(layout);
        var analyzer = useManiaTracker ? null : _analyzers.Require(settings.AnalyzerProviderId);
        var scalePercent = Math.Clamp(settings.OverlayScalePercent, 50, 180);
        var presetWidth = GetPresetWidth(layout);

        var css = _presets.ReadStylesheet(preset.Id) ?? string.Empty;
        if (!string.IsNullOrEmpty(customCss))
        {
            css += Environment.NewLine + customCss;
        }

        var template = _presets.ReadTemplate(preset.Id) ?? string.Empty;
        var interactionCss = RequireRuntimeAsset("interaction.css") + Environment.NewLine +
            RequireRuntimeAsset("resize-handles.css");
        var hostScript = RequireRuntimeAsset("host.js");
        var pauseCoachScript = RequireRuntimeAsset("pause-coach.js");
        var rendererScript = string.Join(Environment.NewLine, RequireRuntimeAsset("snapshot-stream.js"),
            RequireRuntimeAsset("renderer.js"), RequireRuntimeAsset("legacy-renderer.js"));
        var danAssetsScript = BuildDanAssetsScript();
        var adapterScript = analyzer?.ReadBridgeScript() ?? string.Empty;
        var hostSelector = analyzer?.HostSelector ?? ".main-card";

        var setup = BuildSetupScript(
            css, interactionCss, template, hostSelector, analyzer?.PresetAnchorSelector,
            layout, customCss is not null, overlayMode, scalePercent / 100d, presetWidth);
        var observer = BuildRuntimeScript(
            hostScript, pauseCoachScript, rendererScript, danAssetsScript, adapterScript, hostSelector, overlayMode,
            layoutId, scalePercent, viewportLimit, PauseCoachOptions.Default, useManiaTracker);

        return new PresentationScripts(setup, observer);
    }

    public AnalyzerAdapterPackage ResolveAnalyzer(string? analyzerId) => _analyzers.Require(analyzerId);

    internal string ReadTrackerDocument() => RequireRuntimeAsset("tracker.html");

    public static string ResolveLayout(LauncherSettings settings) =>
        NormalizeLayout(BuiltInSkinFolders.ResolveId(settings));

    public static string NormalizeLayout(string? layout) => layout?.Trim().ToLowerInvariant() switch
    {
        RadarPresetId => RadarPresetId,
        ManiaTrackerLikePresetId => ManiaTrackerLikePresetId,
        _ => DefaultPresetId
    };

    public static double GetBaseWidth(string layout) => layout switch
    {
        RadarPresetId => 1080,
        ManiaTrackerLikePresetId => 520,
        _ => 900
    };

    private static string GetPresetWidth(string layout) =>
        ManiaMapAnalyzerOverlay.OverlayStyleBuilder.Pixels(GetBaseWidth(layout), 1d);

    private string RequireRuntimeAsset(string fileName) =>
        _presets.ReadRuntimeAsset(fileName) ?? throw new FileNotFoundException(
            $"Overlay runtime resource '{fileName}' was not found. Rebuild the application package.", fileName);

    private static string BuildDanAssetsScript()
    {
        var root = Path.Combine(AppPaths.ResourceDirectory, "Assets", "overlay", "runtime", "dan-images");
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(
                $"DAN image directory '{root}' was not found. Rebuild the application package.");
        }

        var assets = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(path);
            var mimeType = extension.Equals(".svg", StringComparison.OrdinalIgnoreCase)
                ? "image/svg+xml"
                : extension.Equals(".webp", StringComparison.OrdinalIgnoreCase)
                    ? "image/webp"
                    : null;
            if (mimeType is null)
            {
                continue;
            }

            var key = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            assets[key] = $"data:{mimeType};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
        }

        if (assets.Count == 0)
        {
            throw new InvalidDataException($"DAN image directory '{root}' does not contain supported assets.");
        }

        return "window.__overlayDanAssets=Object.freeze(" + JsonSerializer.Serialize(assets) + ");";
    }

    private static string BuildSetupScript(
        string css,
        string interactionCss,
        string template,
        string hostSelector,
        string? presetAnchorSelector,
        string layout,
        bool customSkin,
        bool transparent,
        double scale,
        string presetWidth)
    {
        string Js(string value) => JsonSerializer.Serialize(value);
        return "window.__overlayFolderSurface?.dispose();(function(){" +
            "var s=document.getElementById('launcher-host-style');if(!s){s=document.createElement('style');s.id='launcher-host-style';document.head.appendChild(s);}s.textContent=" + Js(css) + ";" +
            "var i=document.getElementById('launcher-interaction-style');if(!i){i=document.createElement('style');i.id='launcher-interaction-style';document.head.appendChild(i);}i.textContent=" + Js(interactionCss) + ";" +
            "document.documentElement.style.setProperty('--overlay-host-scale'," + Js(scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)) + ");" +
            "document.documentElement.style.setProperty('--overlay-preset-width'," + Js(presetWidth) + ");" +
            "document.documentElement.classList.remove('overlay-osu-focused');" +
            "document.documentElement.classList.toggle('launcher-overlay-host',true);" +
            "document.documentElement.classList.toggle('launcher-transparent-overlay'," + Bool(transparent) + ");" +
            "document.documentElement.classList.add('overlay-layout-companella');" +
            "document.documentElement.classList.toggle('overlay-layout-custom'," + Bool(customSkin) + ");" +
            "document.documentElement.classList.toggle('overlay-layout-companella-radar'," + Bool(layout == RadarPresetId) + ");" +
            "document.documentElement.classList.toggle('overlay-layout-mania-tracker-like'," + Bool(layout == ManiaTrackerLikePresetId) + ");" +
            "if(!" + Bool(transparent) + "){var fitPreview=function(){var root=document.documentElement,hostScale=parseFloat(root.style.getPropertyValue('--overlay-host-scale'))||1,base=parseFloat(root.style.getPropertyValue('--overlay-preset-width'))||760,available=Math.max(240,(window.innerWidth-36)/hostScale),width=Math.min(base,available);root.style.setProperty('--overlay-preview-width',width+'px');root.style.setProperty('--overlay-preview-fit-ratio',String(width/base));};if(window._overlayPreviewFit)window.removeEventListener('resize',window._overlayPreviewFit);window._overlayPreviewFit=fitPreview;window.addEventListener('resize',fitPreview);fitPreview();}else{if(window._overlayPreviewFit)window.removeEventListener('resize',window._overlayPreviewFit);window._overlayPreviewFit=null;document.documentElement.style.removeProperty('--overlay-preview-width');document.documentElement.style.removeProperty('--overlay-preview-fit-ratio');}" +
            "document.querySelectorAll('[data-overlay-host-root]').forEach(function(node){node.removeAttribute('data-overlay-host-root');});var card=document.querySelector(" + Js(hostSelector) + ");if(card){card.setAttribute('data-overlay-host-root','');card.querySelectorAll('[data-overlay-preset-node],.overlay-pause-coach').forEach(function(node){node.remove();});var markup=" + Js(template) + ";if(markup){var parsed=document.createElement('template');parsed.innerHTML=markup;var anchorSelector=" + Js(presetAnchorSelector ?? string.Empty) + ",anchor=anchorSelector?card.querySelector(anchorSelector):null;Array.from(parsed.content.children).filter(function(node){return node.hasAttribute('data-overlay-preset-node');}).forEach(function(node){card.insertBefore(node,anchor);});}}" +
            "})();";
    }

    private static string BuildRuntimeScript(
        string hostScript,
        string pauseCoachScript,
        string rendererScript,
        string danAssetsScript,
        string adapterScript,
        string hostSelector,
        bool overlayMode,
        long layoutId,
        int scalePercent,
        Size? viewportLimit,
        PauseCoachOptions pauseCoachOptions,
        bool useManiaTracker)
    {
        ArgumentNullException.ThrowIfNull(pauseCoachOptions);
        var configuration = JsonSerializer.Serialize(new
        {
            overlayMode,
            useManiaTracker,
            // Desktop overlay presentation receives the canonical native
            // realtime view-state from the Application runtime. The browser
            // adapter still collects map metadata and gameplay traces, but it
            // must not start a second Pause Coach session on this surface.
            nativeRealtimeAuthority = overlayMode,
            hostSelector,
            layoutId,
            scalePercent,
            overallMsdLabel = UiText.Get("overlay.overall_msd"),
            resultLabels = new
            {
                label = UiText.Get("overlay.result_msd"),
                latest = UiText.Get("overlay.result_msd_latest"),
                latestCompact = UiText.Get("overlay.result_msd_latest_compact"),
                unavailable = UiText.Get("overlay.result_unavailable"),
                dan = UiText.Get("overlay.result_dan"),
                accuracyTimeline = UiText.Get("overlay.result_accuracy_timeline")
            },
            viewportLimit = viewportLimit is { } limit ? new
            {
                width = limit.Width,
                height = limit.Height
            } : null
        });
        var pauseCoachConfiguration = JsonSerializer.Serialize(new
        {
            recentWindowSeconds = pauseCoachOptions.RecentWindowSeconds,
            baselineWindowSeconds = pauseCoachOptions.BaselineWindowSeconds,
            minimumTimingSamples = pauseCoachOptions.MinimumTimingSamples,
            timingBiasThresholdMs = pauseCoachOptions.TimingBiasThresholdMs,
            timingInstabilityUrThreshold = pauseCoachOptions.TimingInstabilityUrThreshold,
            timingInstabilityMultiplier = pauseCoachOptions.TimingInstabilityMultiplier,
            accuracyDropThreshold = pauseCoachOptions.AccuracyDropThreshold,
            missSpikeMultiplier = pauseCoachOptions.MissSpikeMultiplier,
            minimumMissesForSpike = pauseCoachOptions.MinimumMissesForSpike,
            sectionAccuracyDropThreshold = pauseCoachOptions.SectionAccuracyDropThreshold,
            maxTimelineEvents = pauseCoachOptions.MaxTimelineEvents,
            maxTimingSamples = pauseCoachOptions.MaxTimingSamples,
            maxInsights = pauseCoachOptions.MaxInsights
        });
        return "window.__overlayHostConfig=" + configuration + ";window.__overlayPauseCoachOptions=" + pauseCoachConfiguration + ";" + Environment.NewLine +
               danAssetsScript + Environment.NewLine +
               hostScript + Environment.NewLine +
               pauseCoachScript + Environment.NewLine +
               rendererScript + Environment.NewLine +
               adapterScript;
    }

    private static string Bool(bool value) => value ? "true" : "false";
}

public sealed record PresentationScripts(string SetupScript, string ObserverScript);

using System.Text.Json;
using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class BuiltInSkinFolders
{
    internal const string DirectoryName = "Built-in skins";
    internal const string LazerGraphiteId = "lazer-graphite";
    private static readonly (string Id, string Name, Size Size)[] _skins =
    [
        (OverlayPresetCatalog.DefaultPresetId, "Map Card", new(900, 588)),
        (OverlayPresetCatalog.CompanellaPresetId, "Classic", new(900, 588)),
        (OverlayPresetCatalog.RadarPresetId, "Radar", new(1080, 508)),
        (OverlayPresetCatalog.ManiaTrackerLikePresetId, "Mania Tracker Like", new(520, 464)),
        (LazerGraphiteId, "Lazer Graphite", new(360, 131))
    ];

    internal static string Root
    {
        get
        {
            var deployed = RuntimeAssetDeployment.DeployEmbeddedRuntimeAssets(typeof(BuiltInSkinFolders).Assembly, AppPaths.RuntimeDirectory);
            return Path.Combine(deployed, DirectoryName);
        }
    }

    internal static string ResolveId(LauncherSettings settings)
    {
        var id = string.IsNullOrWhiteSpace(settings.OverlayPresetId) || settings.OverlayPresetId == "default"
            ? settings.OverlayLayoutMode
            : settings.OverlayPresetId;
        return _skins.FirstOrDefault(skin => string.Equals(skin.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase)).Id
            ?? OverlayPresetCatalog.DefaultPresetId;
    }

    internal static FolderSkin ForLayout(string layout, string root)
    {
        var preset = _skins.Single(skin => skin.Id == layout);
        return new FolderSkin(preset.Name, Path.Combine(root, preset.Name), preset.Size, IsBuiltIn: true);
    }

    // Assemble the same editable directory for rendering and copying. This runs inside the
    // content-addressed staging directory, before it becomes visible to a running launcher.
    internal static void Deploy(string stagingRoot)
    {
        var overlay = Path.Combine(stagingRoot, "Assets", "overlay");
        var runtime = Path.Combine(overlay, "runtime");
        var badges = Path.Combine(runtime, "dan-images");
        var badgeFiles = Directory.GetFiles(badges, "*", SearchOption.AllDirectories);
        var badgeUrls = badgeFiles.Where(path => Path.GetExtension(path) is ".svg" or ".webp")
            .Select(path => Path.GetRelativePath(badges, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal).ToDictionary(key => key, key => "./dan-images/" + key);
        var assetJson = JsonSerializer.Serialize(badgeUrls, new JsonSerializerOptions { WriteIndented = true });
        var originals = Directory.CreateDirectory(Path.Combine(stagingRoot, DirectoryName)).FullName;
        File.Copy(Path.Combine(stagingRoot, "docs", FolderSkins.PromptFileName),
            Path.Combine(originals, FolderSkins.ReadmeFileName));
        foreach (var (id, name, _) in _skins)
        {
            var destination = Directory.CreateDirectory(Path.Combine(originals, name)).FullName;
            File.Copy(Path.Combine(runtime, "skin-api.js"), Path.Combine(destination, "skin-api.js"));
            File.Copy(Path.Combine(runtime, "skin-input.js"), Path.Combine(destination, "skin-input.js"));
            File.Copy(Path.Combine(runtime, "practice-chip.js"), Path.Combine(destination, "practice-chip.js"));
            File.Copy(Path.Combine(runtime, "practice-chip.css"), Path.Combine(destination, "practice-chip.css"));
            // Graphite ships its complete folder and draws DAN levels as text.
            if (id == LazerGraphiteId)
            {
                continue;
            }
            var source = Path.Combine(overlay, "presets", id);
            File.Copy(Path.Combine(source, "index.html"), Path.Combine(destination, "index.html"));
            File.Copy(Path.Combine(source, "style.css"), Path.Combine(destination, "style.css"));
            if (id != OverlayPresetCatalog.CompanellaPresetId)
            {
                File.Copy(Path.Combine(overlay, "presets", OverlayPresetCatalog.CompanellaPresetId, "style.css"), Path.Combine(destination, "base.css"));
            }
            File.Copy(Path.Combine(runtime, "card-skin.js"), Path.Combine(destination, "skin.js"));
            File.Copy(Path.Combine(runtime, "renderer.js"), Path.Combine(destination, "render.js"));
            File.Copy(Path.Combine(runtime, "interaction.css"), Path.Combine(destination, "details.css"));
            File.WriteAllText(Path.Combine(destination, "dan-assets.json"), assetJson);
            foreach (var file in badgeFiles)
            {
                var target = Path.Combine(destination, "dan-images", Path.GetRelativePath(badges, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }
}

using System.Text.RegularExpressions;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed partial record CustomWidgetTemplate(string PromptTemplate, string StarterCss)
{
    internal string BuildPrompt(string? designBrief) =>
        PromptTemplate.Replace("{{designBrief}}", designBrief?.Trim() ?? string.Empty, StringComparison.Ordinal);

    internal static CustomWidgetTemplate Load(OverlayPresetCatalog catalog, bool english)
    {
        var language = english ? "en" : "ru";
        var guide = ReadRuntimeAsset(catalog, $"custom-skin-{language}.md");
        var starter = ReadRuntimeAsset(catalog, "custom-skin.css");
        var markup = catalog.ReadTemplate(OverlayPresetCatalog.DefaultPresetId)
            ?? throw new InvalidDataException("The Default widget template is missing.");
        var host = ReadRuntimeAsset(catalog, "tracker.html");
        var elementIds = ElementIdRegex().Matches(host + markup)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(id => $"`#{id}`");

        return new CustomWidgetTemplate(guide.Replace("{{elementIds}}", string.Join(", ", elementIds), StringComparison.Ordinal), starter);
    }

    [GeneratedRegex(@"\sid\s*=\s*""([A-Za-z][A-Za-z0-9_-]*)""")]
    private static partial Regex ElementIdRegex();

    private static string ReadRuntimeAsset(OverlayPresetCatalog catalog, string name) =>
        catalog.ReadRuntimeAsset(name) ?? throw new FileNotFoundException($"The custom skin resource '{name}' is missing.", name);
}

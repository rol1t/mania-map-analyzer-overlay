using System.Text.Json;
using System.Text.RegularExpressions;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class CustomWidgetSkinTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"mma-custom-skins-{Guid.NewGuid():N}");

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("two\nlines")]
    public async Task CreatingASkinRequiresAValidName(string name)
    {
        var skins = new CustomWidgetSkins(_directory);

        await Assert.ThrowsAsync<ArgumentException>(() => skins.CreateAsync(name, "html {}"));
        Assert.Empty(skins.List());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedSkinSurvivesReloadAndUsesTheDefaultRenderer(bool useManiaTracker)
    {
        const string css = "html.overlay-layout-custom #status { color: hotpink; }";
        var created = await new CustomWidgetSkins(_directory).CreateAsync("  My custom style  ", css);
        var skins = new CustomWidgetSkins(_directory);
        var service = new OverlayPresentationService(new OverlayPresetCatalog(), new AnalyzerAdapterCatalog(), skins);
        var settings = new LauncherSettings { OverlayPresetId = created.Id };

        Assert.Equal("My custom style", created.Name);
        Assert.Equal(created, Assert.Single(skins.List()));
        Assert.Null(skins.Read("../example"));
        Assert.Null(skins.Read("custom"));
        var custom = service.Build(settings, overlayMode: false, useManiaTracker: useManiaTracker);
        Assert.Contains("classList.toggle('overlay-layout-custom',true)", custom.SetupScript, StringComparison.Ordinal);
        Assert.Contains(css, custom.SetupScript, StringComparison.Ordinal);
        Assert.Contains("overlay-play-result", custom.SetupScript, StringComparison.Ordinal);

        var missing = new OverlayPresentationService(new OverlayPresetCatalog(), new AnalyzerAdapterCatalog(),
            new CustomWidgetSkins(Path.Combine(_directory, "missing")));
        var fallback = missing.Build(settings, overlayMode: false, useManiaTracker: useManiaTracker);
        Assert.Contains("classList.toggle('overlay-layout-custom',false)", fallback.SetupScript, StringComparison.Ordinal);
        Assert.DoesNotContain(css, fallback.SetupScript, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GuideListsCurrentSelectorsWithoutAStyleExample(bool english)
    {
        var catalog = new OverlayPresetCatalog();
        var template = CustomWidgetTemplate.Load(catalog, english);
        var markup = catalog.ReadTemplate(OverlayPresetCatalog.DefaultPresetId) ?? throw new InvalidOperationException();
        var trackerHost = catalog.ReadRuntimeAsset("tracker.html") ?? throw new InvalidOperationException();
        var guide = template.BuildPrompt(null);

        Assert.DoesNotContain("```", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("<div", guide, StringComparison.Ordinal);
        Assert.DoesNotContain(template.StarterCss.TrimEnd(), guide, StringComparison.Ordinal);
        Assert.DoesNotContain("{{elementIds}}", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("{{designBrief}}", guide, StringComparison.Ordinal);
        Assert.Contains("tosu (osu!stable / osu!lazer)", guide, StringComparison.Ordinal);
        Assert.Contains("ManiaTracker API", guide, StringComparison.Ordinal);
        Assert.Contains("Etterna", guide, StringComparison.Ordinal);
        Assert.Contains("#overlay-play-accuracy", guide, StringComparison.Ordinal);
        Assert.All(Regex.Matches(markup + trackerHost, "id=\"([^\"]+)\"").Select(match => match.Groups[1].Value).Distinct(),
            id => Assert.Contains($"`#{id}`", guide, StringComparison.Ordinal));
        Assert.All(Regex.Matches(guide, @"`#([A-Za-z][A-Za-z0-9_-]*)`").Select(match => match.Groups[1].Value).Distinct(),
            id => Assert.Contains($"id=\"{id}\"", markup + trackerHost, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "Сделай узкую горизонтальную строку.\nОставь название и MSD последней игры.",
        "Сделай вертикальный график скиллов на всю высоту.\nСпрячь заголовок карты.")]
    [InlineData(true, "Make a narrow horizontal strip.\nShow only the title and last-play MSD.",
        "Make the skill chart vertical and full height.\nHide the chart title.")]
    public void DesignBriefTakesPrecedenceInTheCopiedPrompt(bool english, string firstBrief, string secondBrief)
    {
        var template = CustomWidgetTemplate.Load(new OverlayPresetCatalog(), english);
        var first = template.BuildPrompt(firstBrief);
        var second = template.BuildPrompt(secondBrief);

        Assert.StartsWith((english ? "# User design brief" : "# Пожелания пользователя") + "\n\n" + firstBrief,
            first.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains(secondBrief, second, StringComparison.Ordinal);
        Assert.DoesNotContain(firstBrief, second, StringComparison.Ordinal);
        Assert.Equal(first.Replace(firstBrief, secondBrief, StringComparison.Ordinal), second);
        Assert.Contains("`!important`", first, StringComparison.Ordinal);
        Assert.Contains("`#overlay-play-result`", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PausedPresentationKeepsTheSavedSelectionAndRendersDefault()
    {
        const string css = "html.overlay-layout-custom #status { color: hotpink; }";
        var skins = new CustomWidgetSkins(_directory);
        var skin = await skins.CreateAsync("Pink", css);
        var settings = new LauncherSettings { OverlayPresetId = skin.Id };
        var service = new OverlayPresentationService(new OverlayPresetCatalog(), new AnalyzerAdapterCatalog(), customSkins: null);

        var scripts = service.Build(settings, overlayMode: true, useManiaTracker: true);

        Assert.Equal(OverlayPresetCatalog.DefaultPresetId, OverlayPresentationService.ResolveLayout(settings));
        Assert.Contains("classList.toggle('overlay-layout-custom',false)", scripts.SetupScript, StringComparison.Ordinal);
        Assert.DoesNotContain(css, scripts.SetupScript, StringComparison.Ordinal);
        Assert.Equal(skin.Id, settings.OverlayPresetId);
        Assert.Equal(skin, new CustomWidgetSkins(_directory).Read(skin.Id));
    }

    [Fact]
    public async Task DeletingACustomSkinLeavesTheOtherSkinsAndFallsBackToDefault()
    {
        const string deletedCss = "html.overlay-layout-custom #status { color: hotpink; }";
        var skins = new CustomWidgetSkins(_directory);
        var deleted = await skins.CreateAsync("Pink", deletedCss);
        var retained = await skins.CreateAsync("Blue", "html.overlay-layout-custom #status { color: blue; }");

        skins.Delete(deleted.Id);
        skins.Delete(deleted.Id);
        Assert.Throws<ArgumentException>(() => skins.Delete(OverlayPresetCatalog.DefaultPresetId));
        Assert.Throws<ArgumentException>(() => skins.Delete("custom-../../other"));
        Assert.Null(skins.Read(deleted.Id));
        Assert.Equal(retained, Assert.Single(new CustomWidgetSkins(_directory).List()));

        var service = new OverlayPresentationService(new OverlayPresetCatalog(), new AnalyzerAdapterCatalog(), skins);
        var scripts = service.Build(new LauncherSettings { OverlayPresetId = deleted.Id }, overlayMode: false, useManiaTracker: true);
        Assert.Contains("classList.toggle('overlay-layout-custom',false)", scripts.SetupScript, StringComparison.Ordinal);
        Assert.DoesNotContain(deletedCss, scripts.SetupScript, StringComparison.Ordinal);
    }

    [Fact]
    public void PreviewRendersSampleDataWithTheRequestedStylesheet()
    {
        const string css = "html.overlay-layout-custom #status { color: hotpink; }";
        const string otherCss = "html.overlay-layout-custom #status { color: blue; }";
        var catalog = new OverlayPresetCatalog();
        var preview = new CustomWidgetPreview(new OverlayPresentationService(), catalog);

        var document = preview.BuildDocument();
        var requested = CustomWidgetPreview.ApplyStylesheetScript(css);
        var changed = CustomWidgetPreview.ApplyStylesheetScript(otherCss);

        Assert.Contains("classList.toggle('overlay-layout-custom',true)", document, StringComparison.Ordinal);
        Assert.Contains("window.__overlayRenderViewState({", document, StringComparison.Ordinal);
        Assert.Contains("\"beatmapId\":\"skin-preview\"", document, StringComparison.Ordinal);
        Assert.Contains("window.__applyCustomSkinPreview", document, StringComparison.Ordinal);
        Assert.Contains(JsonSerializer.Serialize(css), requested, StringComparison.Ordinal);
        Assert.Contains(JsonSerializer.Serialize(otherCss), changed, StringComparison.Ordinal);
        Assert.DoesNotContain(JsonSerializer.Serialize(css), changed, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}

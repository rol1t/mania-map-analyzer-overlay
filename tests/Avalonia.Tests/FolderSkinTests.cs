using System.Net;
using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class FolderSkinTests
{
    [Fact]
    public void DeployedBuiltInsContainTheirEditableRendererStylesAndDanArtwork()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var deployment = RuntimeAssetDeployment.DeployEmbeddedRuntimeAssets(typeof(FolderSkins).Assembly, temp.FullName);
            var originals = new FolderSkins(Path.Combine(deployment, BuiltInSkinFolders.DirectoryName));
            var prompt = File.ReadAllText(Path.Combine(deployment, "docs", "SKIN_PROMPT_EN.txt"));
            Assert.Equal(prompt, File.ReadAllText(Path.Combine(originals.Root, "README.txt")));
            Assert.Equal(new[] { "Classic", "Lazer Graphite", "Mania Tracker Like", "Map Card", "Radar" },
                originals.List().Select(skin => skin.Name).Order(StringComparer.Ordinal));
            var selected = BuiltInSkinFolders.ResolveId(new()
            {
                OverlayPresetId = "lazer-graphite"
            });
            var graphite = BuiltInSkinFolders.ForLayout(selected, originals.Root);
            Assert.Equal("Lazer Graphite", graphite.Name);
            Assert.Equal(new Size(360, 131), graphite.InitialSize);
            Assert.Equal(graphite.DirectoryPath, originals.Find(graphite.Id)?.DirectoryPath);
            foreach (var file in new[] { "index.html", "style.css", "skin.js", "skin-api.js", "skin-input.js" })
            {
                Assert.True(File.Exists(Path.Combine(graphite.DirectoryPath, file)), file);
            }
            foreach (var id in new[] { "map-card", "companella", "companella-radar", "mania-tracker-like" })
            {
                var skin = BuiltInSkinFolders.ForLayout(id, originals.Root);
                Assert.Equal(skin.DirectoryPath, originals.Find(skin.Id)?.DirectoryPath);
                var index = File.ReadAllText(Path.Combine(skin.DirectoryPath, "index.html"));
                foreach (var file in new[] { "render.js", "skin.js", "details.css", "style.css" })
                {
                    Assert.Contains("./" + file, index, StringComparison.Ordinal);
                    Assert.True(File.Exists(Path.Combine(skin.DirectoryPath, file)));
                }
                if (id != "companella")
                {
                    Assert.True(File.Exists(Path.Combine(skin.DirectoryPath, "base.css")));
                }
                using var badges = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(skin.DirectoryPath, "dan-assets.json")));
                Assert.NotEmpty(badges.RootElement.EnumerateObject());
                Assert.All(badges.RootElement.EnumerateObject(), badge =>
                    Assert.True(File.Exists(Path.Combine(skin.DirectoryPath, badge.Value.GetString()!))));
                Assert.True(File.Exists(Path.Combine(skin.DirectoryPath, "skin-api.js")));
                Assert.True(File.Exists(Path.Combine(skin.DirectoryPath, "skin-input.js")));
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void UserSkinsReadmeRefreshesTheEmbeddedPromptAndPreservesPersonalNotes()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var library = new FolderSkins(Path.Combine(temp.FullName, "skins"));
            var readme = Path.Combine(library.PrepareDirectory(), "README.txt");
            using var resource = typeof(FolderSkins).Assembly.GetManifestResourceStream(
                RuntimeAssetDeployment.AssetResourcePrefix + "docs/SKIN_PROMPT_EN.txt");
            using var reader = new StreamReader(resource!);
            var prompt = reader.ReadToEnd().TrimEnd('\r', '\n');
            var original = File.ReadAllText(readme);
            Assert.Contains(prompt, original, StringComparison.Ordinal);
            Assert.Empty(library.List());

            const string notes = "My skin library";
            File.WriteAllText(readme, notes);
            library.PrepareDirectory();
            var withNotes = File.ReadAllText(readme);
            Assert.StartsWith(notes, withNotes, StringComparison.Ordinal);
            Assert.Contains(prompt, withNotes, StringComparison.Ordinal);

            var expected = withNotes + "My footer";
            File.WriteAllText(readme, expected.Replace(prompt, "Previous prompt", StringComparison.Ordinal));
            library.PrepareDirectory();
            Assert.Equal(expected, File.ReadAllText(readme));
            library.PrepareDirectory();
            Assert.Equal(expected, File.ReadAllText(readme));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ServesTheChosenFolderAndResolvesBundledAssetsAfterLocalOverrides()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var library = new FolderSkins(Path.Combine(temp.FullName, "skins"));
            var folder = Directory.CreateDirectory(Path.Combine(library.Root, "Мой виджет"));
            var shared = Directory.CreateDirectory(Path.Combine(temp.FullName, "shared"));
            Directory.CreateDirectory(Path.Combine(library.Root, "incomplete"));
            var index = Path.Combine(folder.FullName, "index.html");
            await File.WriteAllTextAsync(index, "<main>ready</main>");
            await File.WriteAllTextAsync(Path.Combine(shared.FullName, "skin-api.js"), "export {}");
            await File.WriteAllTextAsync(Path.Combine(shared.FullName, "skin-input.js"), "// skin input");
            var images = Directory.CreateDirectory(Path.Combine(shared.FullName, "dan-images"));
            await File.WriteAllTextAsync(Path.Combine(images.FullName, "badge.svg"), "<svg/>");
            await File.WriteAllTextAsync(Path.Combine(shared.FullName, "private.txt"), "private");
            var modules = Directory.CreateDirectory(Path.Combine(folder.FullName, "js"));
            await File.WriteAllTextAsync(Path.Combine(modules.FullName, "мой файл.mjs"), "export default 42");

            var skin = Assert.Single(library.List());
            Assert.Equal(skin, library.Find(skin.Id));
            Assert.Null(library.Find("folder:../shared"));
            Assert.Null(FolderSkins.FindFile(folder.FullName, "../shared/private.txt"));
            await using var server = await FolderSkinServer.StartAsync(skin, shared.FullName, default);
            using var client = new HttpClient { BaseAddress = server.IndexUrl };
            var html = await client.GetStringAsync("index.html");
            Assert.StartsWith("<script src=\".mania-skin-diagnostics.js\"></script><main>ready</main>", html, StringComparison.Ordinal);
            using var module = await client.GetAsync("js/мой файл.mjs");
            Assert.Equal("text/javascript", module.Content.Headers.ContentType?.MediaType);
            Assert.Equal("export default 42", await module.Content.ReadAsStringAsync());
            Assert.Equal("export {}", await client.GetStringAsync("skin-api.js"));
            Assert.Equal("// skin input", await client.GetStringAsync("skin-input.js"));
            Assert.Equal("<svg/>", await client.GetStringAsync("dan-images/badge.svg"));
            var local = Directory.CreateDirectory(Path.Combine(folder.FullName, "dan-images"));
            await File.WriteAllTextAsync(Path.Combine(local.FullName, "badge.svg"), "<svg>mine</svg>");
            Assert.Equal("<svg>mine</svg>", await client.GetStringAsync("dan-images/badge.svg"));
            using var unavailable = await client.GetAsync("private.txt");
            Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
            using var missingPrefix = await client.GetAsync("/index.html");
            Assert.Equal(HttpStatusCode.NotFound, missingPrefix.StatusCode);
            File.Delete(index);
            Assert.Empty(library.List());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}

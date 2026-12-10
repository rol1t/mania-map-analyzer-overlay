using System.Text.Json.Nodes;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LazerChartCacheTests
{
    [Theory]
    [InlineData("MinaCalc4K")]
    [InlineData("MinaCalcOther")]
    [InlineData("ManiaMapAnalyser")]
    [InlineData("legacy")]
    public async Task ReusesOnlyRatingsFromTheInstalledCalculators(string changed)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var cacheDir = Path.Combine(root.FullName, "cache");
            var manifest = Path.Combine(root.CreateSubdirectory("vendor").FullName, "versions.json");
            await File.WriteAllTextAsync(manifest, """{"ManiaMapAnalyser":"3","MinaCalc4K":"72","MinaCalcOther":"74","MinaCalcProfile4K":"75"}""");
            var input = new LazerPlayMsdInput("first chart", 0, [], [], 4, 0, 8, 1, null, ChartOnly: true);
            var calls = 0;
            Task<LazerPlayMsdResult?> Calculate(LazerPlayMsdInput request, CancellationToken token)
            {
                calls++;
                return Task.FromResult<LazerPlayMsdResult?>(new(null, false, new(4, 0, new(
                    [new SkillMetric { Id = "skills.overall", Value = calls }], []))));
            }
            Task<LazerPlayMsdResult?> OpenAndRate(LazerPlayMsdInput request) =>
                new LazerChartCache(cacheDir, root.FullName).CalculateAsync(request, Calculate, CancellationToken.None);

            await OpenAndRate(input);
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "lazer-local.mjs"), "// repackaged bridge");
            var cached = await OpenAndRate(input);
            Assert.Equal(1, cached!.Chart!.Rating.Skills.Single().Value);
            Assert.Equal(1, calls);
            if (changed == "legacy")
            {
                var file = Directory.GetFiles(cacheDir).Single();
                var entry = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
                entry.Remove("Versions");
                await File.WriteAllTextAsync(file, entry.ToJsonString());
            }
            else
            {
                var versions = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
                versions[changed] = "new version";
                await File.WriteAllTextAsync(manifest, versions.ToJsonString());
            }

            await OpenAndRate(input);
            await OpenAndRate(input);
            Assert.Equal(2, calls);
            await OpenAndRate(input with
            {
                Rate = 0.95
            });
            await OpenAndRate(input with
            {
                Mods = ["MR"]
            });
            await OpenAndRate(input with
            {
                RawBeatmap = "revised chart"
            });
            await OpenAndRate(input with
            {
                ChartOnly = false
            });
            await OpenAndRate(input with
            {
                ChartOnly = false
            });
            Assert.Equal(7, calls);
            await OpenAndRate(input with
            {
                IncludeTimeline = true
            });
            await OpenAndRate(input with
            {
                IncludeTimeline = true
            });
            Assert.Equal(8, calls);
            var etterna = input with
            {
                Client = "etterna",
                SimfileDifficulty = "Hard"
            };
            await OpenAndRate(etterna);
            await OpenAndRate(etterna);
            await OpenAndRate(etterna with
            {
                SimfileDifficulty = "Edit"
            });
            await OpenAndRate(etterna with
            {
                Keys = 7
            });
            Assert.Equal(11, calls);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PracticeCacheReusesCurrentResultsAndRejectsThePreviousVibroModel(bool farm)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var versions = new LocalAnalysisVersions("3.0.3", "0.72.3", "0.74.0", "0.75.0");
            var directories = versions.PracticeDirectories(root.FullName, farm);
            var prior = Path.Combine(root.FullName, "6AF016A45DC1C6C6BEF65D94048A4FA489A47B57EB2DC6005F9AB9A8BBF47A61");
            if (farm)
            {
                prior = Path.Combine(prior, "farm-3FDB52E2255AB8D5F4105350BBAD2C2B6D68F0F4B7DD70E08AE87AEE896DC393");
            }
            await AnalysisCacheFile.WriteAsync(Path.Combine(prior, "chart.json"), new PracticeChartData(null, null, 23.5), default);
            Task<PracticeChartData?> Read(string[] paths) => PracticeChartCatalog.ReadOrCalculateAsync(paths, "chart.json", 1,
                _ => throw new InvalidOperationException("Chart was reopened"), null, farm, default);
            Assert.Null(await Read(directories));
            await AnalysisCacheFile.WriteAsync(Path.Combine(directories[0], "chart.json"), new PracticeChartData(null, null, 23.5), default);
            Assert.Equal(23.5, (await Read(directories))?.Msd);
            var upgraded = versions with
            {
                MinaCalc4K = "0.99"
            };
            Assert.Null(await Read(upgraded.PracticeDirectories(root.FullName, farm)));
            Assert.NotEqual(versions.Replay, upgraded.Replay);
            Assert.Equal(versions.Chart, (versions with
            {
                MinaCalcProfile4K = "0.99"
            }).Chart);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

internal sealed record LocalAnalysisVersions(string ManiaMapAnalyser, string MinaCalc4K, string MinaCalcOther, string MinaCalcProfile4K)
{
    internal static readonly Lazy<LocalAnalysisVersions> Installed = new(() => Read(LazerCalculatorServer.EngineDirectory));

    // Bump the affected model when its calculation changes. UI, packaging and bridge revisions do not participate.
    private string ChartEngines => $"{ManiaMapAnalyser}/{MinaCalc4K}/{MinaCalcOther}/prism-0.26";
    internal string Chart => $"{ChartEngines}/chart-1";
    internal string Replay => $"{ChartEngines}/{MinaCalcProfile4K}/score-1";
    internal string Practice => $"{ChartEngines}/{MinaCalcProfile4K}/demands-1/sv-2/vibro-2";
    internal const string Farm = "rosu-pp-4.0.1/farm-1";
    internal const string Timing = "replay-timing-1";

    internal static LocalAnalysisVersions Read(string engineDirectory)
    {
        var path = Path.Combine(engineDirectory, "vendor", "versions.json");
        using var stream = File.OpenRead(path);
        return Read(stream, path);
    }

    internal static LocalAnalysisVersions Read(Stream stream, string source)
    {
        var versions = JsonSerializer.Deserialize<LocalAnalysisVersions>(stream);
        if (versions is null || new[] { versions.ManiaMapAnalyser, versions.MinaCalc4K, versions.MinaCalcOther,
            versions.MinaCalcProfile4K }.Any(string.IsNullOrWhiteSpace))
        {
            throw new JsonException("Missing local calculator version in " + source);
        }
        return versions;
    }

    // These two shipped bridges differ only in optional chart timeline output.
    internal static string NormalizeReplay(string version) => version switch
    {
        "1-C70647E6AC8F0AE34B24DB3457DBA7C0A7331770D3161D89AA79AF69EC7956F4" or
        "1-BE7F66A34341D8536A2CC111FEEEDB7C88752C49821410D84E0EFC890F447D07" =>
            "3.0.3/0.72.3/0.74.0/prism-0.26/0.75.0/score-1",
        _ => version
    };

    internal bool MatchesChart(string? stored, bool timeline) => stored == Chart ||
        (Chart == "3.0.3/0.72.3/0.74.0/prism-0.26/chart-1" &&
         (stored == "FA3F6041FC9973CE188F82FF3C4AA406EDCC5E20B3A125BFB69C92CDFC3C4779" ||
          !timeline && stored == "1879F7049764E7C5BE17BD786A69C1794E13FC47BED9A9DB88AB08962DD37434"));

    internal string[] PracticeDirectories(string root, bool farm)
    {
        var current = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(farm ? Practice + "/" + Farm : Practice)));
        return [Path.Combine(root, current)];
    }
}

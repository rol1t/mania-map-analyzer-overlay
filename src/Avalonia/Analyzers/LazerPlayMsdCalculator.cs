using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

internal static class LazerPlayMsdCalculator
{
    private const string UpstreamCalculator = "https://cdn.jsdelivr.net/gh/LeoBlackMT/osumania_map_analyser@v3.0.3/ManiaMapAnalyser%20by%20Leo_Black/js/ett/calc.js";

    public static async Task<LazerPlayMsdResult?> CalculateAsync(NativeWebView browser, LazerPlayMsdInput input, CancellationToken cancellationToken)
    {
        var root = Path.Combine(AppPaths.ResourceDirectory, "Assets", "analyzer-engines", "mania-map-analyser");
        var coefficients = AsModule(File.ReadAllText(Path.Combine(root, "tracker-wifescore-coefficients.mjs")));
        var calibration = AsModule(File.ReadAllText(Path.Combine(root, "score-performance.mjs"))
            .Replace("./tracker-wifescore-coefficients.mjs", coefficients, StringComparison.Ordinal));
        var calculator = JsonSerializer.Serialize(AsModule(File.ReadAllText(Path.Combine(root, "lazer-play.mjs"))
            .Replace("./score-performance.mjs", calibration, StringComparison.Ordinal)));
        var request = JsonSerializer.Serialize(new
        {
            calculatorUrl = UpstreamCalculator,
            client = "lazer",
            beatmap = input.RawBeatmap,
            accuracy = input.Accuracy,
            counts = input.Counts,
            mods = input.Mods,
            keyCount = input.Keys,
            holdRatio = input.HoldRatio,
            od = input.Od,
            rate = input.Rate,
            offsets = input.Offsets
        });
        var start = $$"""
            (() => {
                globalThis.__lazerPlayMsd = null;
                import({{calculator}}).then(module => module.calculatePlay({{request}})).then(
                    result => { globalThis.__lazerPlayMsd = result ?? {}; },
                    error => { globalThis.__lazerPlayMsd = { error: String(error?.message ?? error) }; });
            })();
            """;

        await browser.InvokeScript(start).WaitAsync(cancellationToken);
        while (true)
        {
            var result = await browser.InvokeScript("JSON.stringify(globalThis.__lazerPlayMsd ?? null)")
                .WaitAsync(cancellationToken);
            if (!string.IsNullOrEmpty(result) && result != "null")
            {
                using var data = JsonDocument.Parse(result);
                // WebView2 JSON-encodes script strings. WKWebView returns the string itself.
                var reply = data.RootElement.ValueKind == JsonValueKind.String
                    ? JsonSerializer.Deserialize<JsonElement>(data.RootElement.GetString()!) : data.RootElement;
                if (reply.ValueKind == JsonValueKind.Object)
                {
                    if (reply.TryGetProperty("error", out var error))
                    {
                        throw new InvalidOperationException(error.GetString() ?? "MinaCalc could not score the play.");
                    }

                    return reply.TryGetProperty("msd", out var value) && value.ValueKind == JsonValueKind.Number &&
                        value.TryGetDouble(out var msd) && double.IsFinite(msd) && msd > 0 &&
                        reply.TryGetProperty("usedReplay", out var method) && method.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? new LazerPlayMsdResult(msd, method.GetBoolean()) : null;
                }
            }

            await Task.Delay(150, cancellationToken);
        }
    }

    private static string AsModule(string source) =>
        "data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
}

internal sealed record LazerPlayMsdResult(double Msd, bool UsedReplay);

internal sealed record LazerPlayMsdInput(string RawBeatmap, double Accuracy, int[] Counts, string[] Mods, int Keys,
    double HoldRatio, double? Od, double Rate, double?[]? Offsets);

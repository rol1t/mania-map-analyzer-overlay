using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

internal sealed class LazerChartCache(string directory, string engineDirectory)
{
    private sealed record Versions(string ManiaMapAnalyser, string MinaCalc4K, string MinaCalcOther, string? ChartModel);
    private sealed record Entry(Versions Versions, LocalLazerChart Chart);
    internal static LazerChartCache OpenInstalled() => new(Path.Combine(AppPaths.DataDirectory, "lazer-chart-cache"),
        LazerCalculatorServer.EngineDirectory);

    private readonly Lazy<LocalAnalysisVersions?> _versions = new(() => ReadVersions(engineDirectory));

    private static LocalAnalysisVersions? ReadVersions(string engineDirectory)
    {
        try
        {
            return LocalAnalysisVersions.Read(engineDirectory);
        }
        catch (Exception ex) when (IsCacheError(ex))
        {
            AppLogger.Warning("Reading local calculator versions", ex.Message);
            return null;
        }
    }

    public async Task<LazerPlayMsdResult?> CalculateAsync(LazerPlayMsdInput input,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, CancellationToken token)
    {
        if (!input.ChartOnly || _versions.Value is not { } versions)
        {
            return await calculate(input, token).ConfigureAwait(false);
        }

        var chartHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.RawBeatmap)));
        var key = JsonSerializer.SerializeToUtf8Bytes(new
        {
            chartHash,
            input.Rate,
            input.Mods,
            input.IncludeTimeline,
            input.Od
        });
        if (input.SimfileDifficulty is not null)
        {
            key = JsonSerializer.SerializeToUtf8Bytes(new
            {
                request = Convert.ToHexString(SHA256.HashData(key)),
                input.SimfileDifficulty,
                input.Keys
            });
        }
        var path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(key)) + ".json");
        var entry = await AnalysisCacheFile.ReadAsync<Entry>(path, token).ConfigureAwait(false);
        if (entry?.Versions is { } stored && stored.ManiaMapAnalyser == versions.ManiaMapAnalyser &&
            stored.MinaCalc4K == versions.MinaCalc4K && stored.MinaCalcOther == versions.MinaCalcOther &&
            versions.MatchesChart(stored.ChartModel, input.IncludeTimeline) &&
            entry.Chart is { Keys: > 0, Rating: { Skills.Count: > 0, Ranks: not null } })
        {
            return new(null, false, entry.Chart);
        }

        var result = await calculate(input, token).ConfigureAwait(false);
        if (result?.Chart is not { Keys: > 0, Rating.Skills.Count: > 0 } chart)
        {
            return result;
        }

        var current = new Versions(versions.ManiaMapAnalyser, versions.MinaCalc4K, versions.MinaCalcOther, versions.Chart);
        await AnalysisCacheFile.WriteAsync(path, new Entry(current, chart), token).ConfigureAwait(false);
        return result;
    }

    private static bool IsCacheError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException;
}

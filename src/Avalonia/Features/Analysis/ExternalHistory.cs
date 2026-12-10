using System.Globalization;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record ExternalAttempt(string Player, DateTimeOffset PlayedAt, string ChartKey, StableScore? Stable = null, EtternaScore? Etterna = null);

internal sealed class ExternalHistory
{
    private readonly Dictionary<string, StableChart> _stable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CatalogChart> _etterna = new(StringComparer.OrdinalIgnoreCase);
    private readonly EtternaLibrary? _etternaLibrary;
    private readonly Dictionary<(string Key, double Rate), VibroInfo?> _rateVibro = [];
    internal IReadOnlyDictionary<string, StableChart> StableCharts => _stable;
    internal IReadOnlyDictionary<string, CatalogChart> EtternaCharts => _etterna;
    private readonly Dictionary<(string, double, bool), LocalLazerChart?> _ranked = [];
    internal async Task<LocalLazerChart?> RateSimfileAsync(CatalogChart chart, double rate,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, CancellationToken token, bool includeTimeline = false)
    {
        var key = (chart.Chart.Hash, rate, includeTimeline);
        if (_ranked.TryGetValue(key, out var saved))
        {
            return saved;
        }

        if (chart.Simfile is not { } sim || chart.Chart.Keys is not (4 or 6 or 7) || new FileInfo(sim.Path).Length > 4194304)
        {
            return null;
        }

        LocalLazerChart? rating;
        try
        {
            var raw = await File.ReadAllTextAsync(sim.Path, token).ConfigureAwait(false);
            rating = (await calculate(new(raw, 0, [], [], chart.Chart.Keys, 0, null, rate, null, ChartOnly: true,
            Client: "etterna", SimfileDifficulty: sim.Difficulty, IncludeTimeline: includeTimeline), token).ConfigureAwait(false))?.Chart;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Text.Json.JsonException ||
            ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            AppLogger.Debug("Estimating the local Etterna DAN", ex.Message);
            return null;
        }
        return _ranked[key] = rating?.Keys == chart.Chart.Keys ? rating : null;
    }
    private Dictionary<string, string?>? _titles;

    internal string? FindTitle(string title)
    {
        _titles ??= IndexTitles();
        return _titles.GetValueOrDefault(NormalizeTitle(title));
    }

    private static string NormalizeTitle(string title) => title.Trim().Replace(" – ", " - ").Replace(" — ", " - ");

    private Dictionary<string, string?> IndexTitles()
    {
        var titles = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var stable in _stable.Values)
        {
            Add(stable.Chart.Title, stable.Chart.Hash);
            if (stable.NativeTitle is { } native)
            {
                Add(native, stable.Chart.Hash);
            }
        }
        foreach (var entry in _etterna.Values)
        {
            Add(entry.Chart.Title, entry.Chart.Hash);
        }
        return titles;

        void Add(string caption, string hash)
        {
            var title = NormalizeTitle(caption);
            if (!titles.TryAdd(title, hash) && !string.Equals(titles[title], hash, StringComparison.OrdinalIgnoreCase))
            {
                titles[title] = null;
            }
        }
    }

    internal ExternalHistory(Dictionary<string, StableChart> charts)
    {
        _stable = charts;
        Attempts = [];
    }

    internal IReadOnlyList<ExternalAttempt> Attempts
    {
        get;
    }
    internal ExternalHistory(LocalGame game, string root, CancellationToken token)
    {
        if (game == LocalGame.Stable)
        {
            var lib = new StableLibrary(root);
            _stable = lib.ReadCharts(token);
            Attempts = lib.Scores(token).Select(s => new ExternalAttempt(s.Player, s.At, s.Hash, s)).ToArray();
        }
        else
        {
            var lib = _etternaLibrary = new EtternaLibrary(root);
            _etterna = lib.Charts(token).ToDictionary(c => c.Chart.Hash, StringComparer.OrdinalIgnoreCase);
            var scores = lib.Scores(token);
            var ambiguous = scores.GroupBy(s => s.Player, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Select(s => s.ProfileId).Distinct().Skip(1).Any()).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Attempts = scores.Select(s => new ExternalAttempt(ambiguous.Contains(s.Player) ? $"{s.Player} ({s.ProfileId})" : s.Player, s.At, s.ChartKey, Etterna: s)).ToArray();
        }
    }
    internal async Task<ReplayImportProgress> ImportAsync(IEnumerable<ExternalAttempt> attempts, PlayMsdHistory history,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, IProgress<ReplayImportProgress>? progress, CancellationToken token)
    {
        var selected = attempts.ToArray();
        var status = new ReplayImportProgress(selected.Length);
        foreach (var attempt in selected)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (attempt.Stable is { } stable && !_stable.ContainsKey(stable.Hash))
                {
                    status = status with
                    {
                        Skipped = status.Skipped + 1,
                        Issues = status.Issues + new LocalPreparationIssues(Missing: 1)
                    };
                    progress?.Report(status);
                    continue;
                }
                var cached = await StoreAsync(attempt, history, calculate, token);
                status = cached switch
                {
                    true => status with { Cached = status.Cached + 1 },
                    false => status with { Processed = status.Processed + 1 },
                    null => status with { Skipped = status.Skipped + 1 }
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ReplayAnalysisException or InvalidOperationException or ArgumentException ||
                ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                AppLogger.Warning("Importing an offline result", ex.Message);
                status = status with
                {
                    Skipped = status.Skipped + 1,
                    Issues = status.Issues + (ex is FileNotFoundException ? new LocalPreparationIssues(Missing: 1) : new LocalPreparationIssues(Unreadable: 1))
                };
            }
            progress?.Report(status);
        }
        return status;
    }

    private async Task<bool?> StoreAsync(ExternalAttempt attempt, PlayMsdHistory history,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, CancellationToken token)
    {
        var version = LazerReplayImport.InstalledVersion.Value;
        if (attempt.Etterna is { } e)
        {
            _etterna.TryGetValue(e.ChartKey, out var chart);
            var keys = chart?.Chart.Keys ?? 0;
            if (keys == 0)
            {
                return null;
            }

            var stamp = new ReplayStamp(LocalGames.ArchiveId("Etterna/" + e.ProfileId + "/" + e.ScoreKey), e.ChartKey, e.ScoreKey, version, attempt.Player,
                e.Mods, e.Passed, chart?.Chart.Title ?? e.Title, 0, "etterna");
            var input = new TosuBeatmapSnapshot(new("etterna-" + e.ChartKey, e.ChartKey), e.ChartKey, new(), e.Rate, [], e.At)
            {
                FinalAccuracy = e.Accuracy,
                EtternaDifficulty = e.ChartKey,
                FinalClient = "etterna-local"
            };
            var snapshot = new AnalysisSnapshot
            {
                Difficulty = new()
                {
                    Keys = keys,
                    PerformanceMsd = e.Passed ? e.Ssr : null,
                    PerformanceAccuracy = e.Accuracy,
                    PerformancePassed = e.Passed,
                    PerformanceProvider = "Etterna SSR"
                }
            };
            // Native validations and SSR can change when Etterna recalculates the same score.
            if (await history.ArchivedEqualsAsync(stamp, e.Profile, snapshot.Difficulty.PerformanceMsd, e.Accuracy, token))
            {
                return true;
            }

            if (e.Passed && chart is not null && await RateSimfileAsync(chart, e.Rate, calculate, token).ConfigureAwait(false) is { } nativeChart)
            {
                var vibro = chart.Data.Vibro;
                if (e.Rate != 1 && !_rateVibro.TryGetValue((e.ChartKey, e.Rate), out vibro))
                {
                    vibro = _etternaLibrary!.Charts(token, e.Rate, e.ChartKey).FirstOrDefault()?.Data.Vibro;
                    _rateVibro[(e.ChartKey, e.Rate)] = vibro;
                }
                snapshot = snapshot with
                {
                    Ranks = nativeChart.Rating.Ranks,
                    Skills = nativeChart.Rating.Skills,
                    Difficulty = snapshot.Difficulty with
                    {
                        LnPercent = nativeChart.HoldRatio * 100,
                        Vibro = vibro
                    }
                };
            }

            var result = await history.ApplyResultAsync(input, snapshot, token, stamp, e.Profile);
            return result.Status == PlaySaveStatus.WriteFailed ? null : false;
        }
        if (attempt.Stable is not { } s || !_stable.TryGetValue(s.Hash, out var entry) || s.Counts.Total <= 0)
        {
            return null;
        }

        var bytes = await StableLibrary.ReadChartAsync(entry, token);
        if (bytes is null)
        {
            throw new FileNotFoundException("The chart associated with a saved score is unavailable.", entry.Chart.BeatmapFile);
        }

        var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var chartData = s.InDatabase ? null : OsuBeatmapParser.Parse(raw, s.Hash);
        var passed = chartData is null || s.Counts.Total >= chartData.HitObjects.Length;
        var sv2 = (s.Mods & (1 << 29)) != 0;
        var perfect = sv2 ? 305d : 300d;
        var acc = (s.Counts.Perfect * perfect + s.Counts.Great * 300.0 + s.Counts.Good * 200.0 + s.Counts.Ok * 100.0 + s.Counts.Meh * 50.0) / (s.Counts.Total * perfect);
        var rate = (s.Mods & 64) != 0 ? 1.5 : (s.Mods & 256) != 0 ? .75 : 1;
        var safeMods = 1 | 8 | 32 | 64 | 256 | 512 | 1024 | 16384 | (1 << 29) | (1 << 30);
        var mods = new List<string>();
        foreach (var (bit, name) in new[] { (1, "NF"), (8, "HD"), (32, "SD"), (64, "DT"), (256, "HT"), (512, "NC"), (1024, "FL"), (16384, "PF"), (1 << 29, "V2"), (1 << 30, "MR") })
        {
            if ((s.Mods & bit) != 0)
            {
                mods.Add(name);
            }
        }

        if ((s.Mods & ~safeMods) != 0)
        {
            mods.Add("unsupported");
        }

        var id = s.ArchiveId;
        var stableStamp = new ReplayStamp(id, entry.Chart.Hash, s.ReplayPath is { } file ? new FileInfo(file).Length.ToString(CultureInfo.InvariantCulture) : "", version, s.Player, string.Join(',', mods), passed, entry.Chart.Title, s.Score, "stable");
        var mapId = entry.Chart.OnlineId > 0 ? entry.Chart.OnlineId.ToString(CultureInfo.InvariantCulture) : PlayMsdHistory.LocalChartId(raw);
        var inputStable = new TosuBeatmapSnapshot(new(mapId, s.Hash), raw, new(), rate, [.. mods], s.At)
        {
            FinalClient = "stable",
            FinalJudgements = s.Counts,
            FinalAccuracy = acc
        };
        if (await history.RestoreImportedAsync(stableStamp, inputStable, token, calculate) is { } saved)
        {
            return saved == PlaySaveStatus.WriteFailed ? null : true;
        }

        chartData ??= OsuBeatmapParser.Parse(raw, s.Hash);
        var hold = chartData.HitObjects.Count(h => h.IsLongNote) / (double)Math.Max(1, chartData.HitObjects.Length);
        var odLine = raw.Split('\n').FirstOrDefault(l => l.StartsWith("OverallDifficulty:", StringComparison.Ordinal));
        var od = double.TryParse(odLine?.Split(':').Last(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : (double?)null;
        ReplayTiming? timing = null;
        if (s.ReplayPath is { } replayFile && passed && rate == 1 && (s.Mods & ~((1 << 29) | 8 | 1)) == 0 && od.HasValue &&
            !chartData.HasLongNotes && new FileInfo(replayFile).Length is > 0 and <= 33554432)
        {
            try
            {
                var replay = StableOsrReplayReader.Read(await File.ReadAllBytesAsync(replayFile, token).ConfigureAwait(false));
                if (string.Equals(replay.Metadata.BeatmapHash, s.Hash, StringComparison.OrdinalIgnoreCase) && replay.Metadata.PlayedAt == s.At)
                {
                    timing = LazerPlayRating.RecoverRiceTiming(chartData, replay.InputEvents, s.Counts, od.Value, rate, stable: true, scoreV2: sv2);
                }
            }
            catch (Exception ex) when (ex is IOException or ReplayAnalysisException or ArgumentException)
            {
                AppLogger.Debug("Reading stable replay timing", ex.Message);
            }
        }
        if (timing is not null)
        {
            inputStable = inputStable with
            {
                FinalAccuracyTimeline = timing.Accuracy
            };
        }

        var rated = passed && (s.Mods & ~safeMods) == 0 ? await calculate(new(raw, acc, s.Counts.ToArray(), [.. mods], chartData.KeyCount, hold, od, rate, timing?.Offsets, Client: "stable"), token) : null;
        var snapshotStable = new AnalysisSnapshot
        {
            Beatmap = new() { Id = mapId, OverallDifficulty = od },
            Ranks = rated?.Chart?.Rating.Ranks ?? [],
            Skills = rated?.Chart?.Rating.Skills ?? [],
            Difficulty = new()
            {
                Keys = chartData.KeyCount,
                Vibro = rated?.Chart?.Vibro,
                LnPercent = 100 * hold,
                PerformancePassed = passed,
                PerformanceMsd = rated?.Msd,
                PerformanceAccuracy = acc,
                PerformanceProvider = rated?.Msd is > 0 ? (rated.UsedReplay ? "MinaCalc · replay" : "MinaCalc · estimate") : "osu!stable"
            }
        };
        var stored = await history.ApplyResultAsync(inputStable, snapshotStable, token, stableStamp, rated?.Profile);
        return stored.Status == PlaySaveStatus.WriteFailed ? null : false;
    }
}

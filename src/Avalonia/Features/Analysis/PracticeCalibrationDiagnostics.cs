using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Realms.Exceptions;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class PracticeCalibrationDiagnostics
{
    private const string Diagnostics = "--practice-diagnostics";
    private const string Benchmark = "--practice-benchmark";
    private const string Overall = "--compare-overall";
    private const int FixtureSize = 10_000;
    private const string FixturePlayer = "Fixture";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.FirstOrDefault() is not (Diagnostics or Benchmark or Overall))
        {
            return false;
        }

        try
        {
            if (args is [Overall, var output])
            {
                using var writer = File.CreateText(output);
                EtternaOverallDiagnostics.WriteControlComparison(writer);
            }
            else if (args is [Overall])
            {
                EtternaOverallDiagnostics.WriteControlComparison(Console.Out);
            }
            else if (args is [Benchmark, var benchmarkOutput])
            {
                Write(benchmarkOutput, BenchmarkFixture());
            }
            else if (args is [Diagnostics, var syntheticOutput, "--synthetic"])
            {
                var fit = PracticeCalibrationEvaluation.Fit(Fixture(), CancellationToken.None);
                Write(syntheticOutput, new
                {
                    Source = "synthetic",
                    Model = PracticeCalibration.ModelVersion,
                    Result = fit.Report
                });
            }
            else if (args[0] == Diagnostics && args.Length is >= 2 and <= 4)
            {
                WriteArchiveReportAsync(args[1], args.Length >= 3 ? args[2] : null, args.Length == 4 ? args[3] : AppPaths.DataDirectory)
                    .GetAwaiter().GetResult();
            }
            else
            {
                throw new ArgumentException(
                    "Use --practice-diagnostics REPORT.json [PLAYER [DATA_DIRECTORY]], --practice-diagnostics REPORT.json --synthetic, " +
                    "--practice-benchmark REPORT.json or --compare-overall [REPORT.txt].");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException)
        {
            Console.Error.WriteLine(ex.Message);
            exitCode = 1;
        }
        return true;
    }

    private static async Task WriteArchiveReportAsync(string output, string? player, string dataDirectory)
    {
        var root = Path.GetFullPath(dataDirectory);
        var relative = Path.GetRelativePath(root, Path.GetFullPath(output));
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Write the report outside the application data directory.");
        }
        const string resource = RuntimeAssetDeployment.AssetResourcePrefix + "Assets/analyzer-engines/mania-map-analyser/vendor/versions.json";
        using var versionFile = typeof(PracticeCalibrationDiagnostics).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("The application has no embedded analyzer version manifest.");
        var versions = LocalAnalysisVersions.Read(versionFile, resource);
        var stopwatch = Stopwatch.StartNew();
        var archive = new PlayMsdHistory(Path.Combine(root, "play-msd"));
        var rows = await archive.ReadArchiveAsync(CancellationToken.None, verifyVibro: false).ConfigureAwait(false);
        var playerRows = rows.Where(play => play.Keys == 4 && LocalLibrary.OsuMania.Includes(play.Replay?.Source)).ToArray();
        var matching = playerRows.Select(play => play.Replay!.Player).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        if (player is null && matching.Length > 1)
        {
            throw new ArgumentException("The archive contains several 4K profiles. Specify PLAYER.");
        }
        var owner = player ?? matching.FirstOrDefault();
        var scoped = owner is null ? [] : playerRows.Where(play => string.Equals(play.Replay!.Player, owner, StringComparison.OrdinalIgnoreCase)).ToArray();
        var archiveMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
        stopwatch.Restart();
        var metadata = InstalledMetadata();
        var metadataMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
        stopwatch.Restart();
        var practiceRoot = Path.Combine(root, "practice-charts");
        var standard = versions.PracticeDirectories(practiceRoot, false);
        var farm = versions.PracticeDirectories(practiceRoot, true);
        async Task<PracticeChartData?> Cached(string hash, double rate, CancellationToken token)
        {
            if (!AttemptVariant.IsHash(hash, 32) && !AttemptVariant.IsHash(hash, 64) || !double.IsFinite(rate) || rate is < .5 or > 2)
            {
                return null;
            }
            var name = hash.ToUpperInvariant() + "-" + rate.ToString("R", CultureInfo.InvariantCulture) + ".json";
            var data = await ReadCached(standard, name, token).ConfigureAwait(false);
            if (data is not null || rate is not (1 or .75 or 1.5))
            {
                return data;
            }
            name = hash.ToUpperInvariant() + "-1.json";
            var baseData = await ReadCached(farm, name, token).ConfigureAwait(false);
            return rate == 1 ? baseData : baseData?.Farm?.FirstOrDefault(variant => variant.Rate == rate) is { } match
                ? match.Data with
                {
                    HoldRatio = match.HoldRatio
                } : null;
        }

        var fit = await PracticeCalibrationArchive.FitAsync(scoped, metadata, versions.Replay, CancellationToken.None, measureExtensions: true,
            readCached: Cached).ConfigureAwait(false);
        Write(output, new
        {
            Source = "local-archive",
            Model = PracticeCalibration.ModelVersion,
            ReplayVersion = versions.Replay,
            ArchiveRows = scoped.Length,
            RecordedPasses = scoped.Count(play => play.Passed == true),
            RecordedFailures = scoped.Count(play => play.Passed == false),
            UnknownOutcome = scoped.Count(play => play.Passed is null),
            FeatureCoverage = scoped.Length == 0 ? 0 : (double)fit.Report.FeatureRows / scoped.Length,
            ArchiveMilliseconds = archiveMilliseconds,
            MetadataCharts = metadata.Length,
            MetadataMilliseconds = metadataMilliseconds,
            FitMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            Result = fit.Report
        });
    }

    private static CatalogChart[] InstalledMetadata()
    {
        var locations = OsuDataLocations.Resolve([]);
        var installed = new List<InstalledChart>();
        try
        {
            using var lazer = locations.OpenLazer();
            if (lazer is not null)
            {
                installed.AddRange(lazer.ListPracticeCharts(CancellationToken.None));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RealmException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("Local lazer chart metadata is unavailable. The diagnostic will use cached demands.");
        }
        try
        {
            if (locations.Stable is { } stable)
            {
                installed.AddRange(new StableLibrary(stable).ReadCharts(CancellationToken.None).Values.Select(item => item.Chart));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("Local stable chart metadata is unavailable. The diagnostic will use cached demands.");
        }
        var noDemands = new PracticeChartData(null, null);
        return installed.Where(chart => chart.Keys == 4).Select(chart => new CatalogChart(chart, noDemands)).ToArray();
    }

    private static async Task<PracticeChartData?> ReadCached(string[] directories, string name, CancellationToken token)
    {
        foreach (var directory in directories)
        {
            if (await AnalysisCacheFile.ReadAsync<PracticeChartData>(Path.Combine(directory, name), token, logErrors: false).ConfigureAwait(false) is { } data)
            {
                return data;
            }
        }
        return null;
    }

    internal static PracticeCalibrationObservation[] Fixture(int count = FixtureSize)
    {
        var random = new Random(31842);
        var initial = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var observations = new PracticeCalibrationObservation[count];
        for (var i = 0; i < observations.Length; i++)
        {
            var chart = (i * 137) % 1200;
            var band = chart % 3;
            var rate = chart % 5 == 0 ? 15000 : chart % 7 == 0 ? 7500 : 10000;
            var client = chart % 7 == 0 ? "stable" : "lazer";
            var revision = chart.ToString("X32", CultureInfo.InvariantCulture);
            var variant = new AttemptVariant(revision, new(client, 4, rate, rate == 15000 ? "DT" : rate == 7500 ? "HT" : "", null));
            var features = new PracticeCalibrationFeatures($"F{chart}", variant, band switch
            {
                0 => -3,
                1 => -.5,
                _ => 2
            },
                EtternaPlayerRating.SkillNames[chart % EtternaPlayerRating.SkillNames.Length], 70 + chart % 240, (chart % 70) / 100d,
                chart % 11 == 0 ? "light" : "none", -2 + chart % 7, -2 + chart % 5);
            var passed = random.NextDouble() < (band switch
            {
                0 => .29,
                1 => .69,
                _ => .94
            });
            bool? outcome = i % 91 == 0 ? null : passed;
            var accuracy = passed && i % 23 != 0 ? .928 + band * .02 + .03 * random.NextDouble() - .015 : (double?)null;
            observations[i] = new(new Guid(i + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), initial.AddMinutes(i), features, outcome, accuracy);
        }
        return observations;
    }

    private static object BenchmarkFixture()
    {
        var fixture = Fixture();
        var plays = fixture.Select(row =>
        {
            var variant = row.Features.Variant;
            return new Play(20, row.StableAccuracy ?? .92, variant.Conditions.RateTicks / 10000d, "fixture", row.At,
                Passed: row.Passed, Replay: new(row.Id, variant.Revision, "", "fixture", FixturePlayer, variant.Conditions.Mods,
                    row.Passed == true, row.Features.Family, 0, variant.Conditions.Client), Keys: 4, StableAccuracy: row.StableAccuracy);
        }).ToArray();
        var queries = plays.Where(play => play.Passed.HasValue).Take(1200).ToArray();
        var linear = plays.Select(play => (Variant: AttemptVariant.For(play), At: play.CapturedAt)).ToArray();
        var keys = queries.Select(AttemptVariant.For).ToArray();
        var charts = fixture.Select(row => row.Features).DistinctBy(features => features.Family).Select(features =>
        {
            var variant = features.Variant;
            var chart = new InstalledChart(variant.Revision, features.Family, 4, 5, 0, 130000,
                FromStable: variant.Conditions.Client == "stable");
            return new CatalogChart(chart, new(Enumerable.Repeat(19.5 - features.Margin, 7).ToArray(), null, 20));
        }).ToArray();
        var profile = new RatingProfile(19.5, Enumerable.Repeat(19.5f, 7).ToArray(), 24);
        var index = new HomeAttemptHistory(plays, FixturePlayer, LocalLibrary.OsuMania);
        long Scan()
        {
            long sum = 0;
            foreach (var key in keys)
            {
                DateTimeOffset? previous = null, latest = null;
                foreach (var item in linear)
                {
                    if (item.Variant == key)
                    {
                        previous = latest;
                        latest = item.At;
                    }
                }
                sum += previous?.UtcTicks % 109 ?? 0;
            }
            return sum;
        }

        long Lookup()
        {
            long sum = 0;
            foreach (var query in queries)
            {
                var replay = query.Replay!;
                var summary = index.Read(replay.ChartHash, null, replay.Source, query.Keys, query.Rate, replay.Mods);
                sum += summary.Previous?.CapturedAt.UtcTicks % 109 ?? 0;
            }
            return sum;
        }

        long Recommend() => PracticeAdvisor.Recommend(charts, profile, index, 4, PracticeCategory.FirstPass, false, false).Length;
        _ = Lookup();
        _ = Recommend();
        _ = PracticeCalibrationEvaluation.Fit(fixture[..500], CancellationToken.None);
        var linearScan = Measure(Scan);
        var indexed = Measure(Lookup);
        if (linearScan.Checksum != indexed.Checksum)
        {
            throw new InvalidOperationException("The indexed and linear benchmark lookups returned different attempts.");
        }
        return new
        {
            Attempts = fixture.Length,
            Queries = queries.Length,
            Maps = charts.Length,
            IndexConstruction = Measure(() => new HomeAttemptHistory(plays, FixturePlayer, LocalLibrary.OsuMania)
                .Read(plays[0].Replay!.ChartHash, null, plays[0].Replay!.Source, 4, plays[0].Rate, plays[0].Replay!.Mods).AttemptCount),
            IndexedLookup = indexed,
            LinearScanReference = linearScan,
            FirstPassRecommendations = Measure(Recommend),
            CalibrationFit = Measure(() => PracticeCalibrationEvaluation.Fit(fixture, CancellationToken.None).Report.Forecasts)
        };
    }

    private static Measurement Measure(Func<long> action)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        var checksum = action();
        return new(stopwatch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocated, checksum);
    }

    private sealed record Measurement(double Milliseconds, long AllocatedBytes, long Checksum);

    private static void Write(string path, object report) => File.WriteAllText(path, JsonSerializer.Serialize(report, _json));
}

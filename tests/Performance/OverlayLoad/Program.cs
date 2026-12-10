using System.Diagnostics;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Performance;

internal static class Program
{
    private const int Samples = 5000;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Pass the output JSON path.");
            return 2;
        }

        var timeline = new DifficultyTimelineSnapshot
        {
            DurationMs = 128000,
            Points = Enumerable.Range(0, 128).Select(i => new DifficultyTimelinePoint { TimeMs = i * 1000, Value = 12 + i % 14 }).ToArray()
        };
        var analysis = new AnalysisSnapshot
        {
            Beatmap = new() { Id = "perf", Artist = "Fixture", Title = "Gameplay", Version = "4K" },
            Difficulty = new() { Keys = 4, StarRating = 5.8, RiceTimeline = timeline, LnTimeline = timeline },
            Skills = Enumerable.Range(0, 8).Select(i => new SkillMetric { Id = $"skill-{i}", Value = 15 + i }).ToArray()
        };
        var state = new OverlayRuntimeState
        {
            BeatmapId = analysis.Beatmap.Id,
            LatestAnalysis = analysis,
            GameplayStateKnown = true,
            OverlayMode = true,
            IsPlaying = true,
            PresentationReady = true
        };

        var results = Enum.GetValues<Scenario>().Select(scenario => Measure(scenario, state)).ToArray();
        File.WriteAllText(args[0], JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var r in results)
        {
            Console.WriteLine($"{r.Scenario}: P99 {r.P99Ms:F4} ms, {r.BytesPerUpdate:F0} B/update, {r.Deliveries} deliveries; {(r.Passed ? "PASS" : "FAIL")}");
        }

        return results.All(r => r.Passed) ? 0 : 1;
    }

    private static Result Measure(Scenario scenario, OverlayRuntimeState state)
    {
        // Warm JIT and JSON metadata on a separate publisher, outside the measurement.
        Run(scenario, state, 512);
        return Run(scenario, state, Samples);
    }

    private static Result Run(Scenario scenario, OverlayRuntimeState state, int count)
    {
        var deliveries = 0;
        long lastVersion = 0;
        Action? pending = null;
        var publisher = new LatestWinsSnapshotPublisher<OverlayViewState>(view =>
        {
            _ = JsonSerializer.Serialize(view, _json);
            lastVersion = view.Version;
            deliveries++;
            return Task.CompletedTask;
        }, dispatch: scenario == Scenario.BusyUi ? action => pending = action : null);
        publisher.BeginPresentationSession();
        publisher.SetBrowserReady(true);
        publisher.SetPresentationVisible(scenario != Scenario.Hidden);
        state = state with
        {
            PresentationVisible = scenario != Scenario.Hidden
        };

        var samples = new double[count];
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++)
        {
            var start = Stopwatch.GetTimestamp();
            publisher.Submit(OverlayViewStateComposer.Compose(state, i + 1));
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        var bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)count;
        pending?.Invoke();
        Array.Sort(samples);
        var p99 = samples[(int)Math.Ceiling(count * 0.99) - 1];
        var expected = scenario switch
        {
            Scenario.Hidden => 0,
            Scenario.BusyUi => 1,
            _ => count
        };
        var budget = scenario == Scenario.Visible ? 1.0 : 0.25;
        var allocationBudget = scenario == Scenario.Visible ? 128 * 1024 : 16 * 1024;
        var passed = deliveries == expected && (expected == 0 || lastVersion == count) && p99 <= budget && bytes <= allocationBudget;
        return new(scenario.ToString(), count, deliveries, p99, budget, bytes, allocationBudget, passed);
    }

    private enum Scenario
    {
        Hidden, Visible, BusyUi
    }
    private sealed record Result(string Scenario, int Samples, int Deliveries, double P99Ms, double BudgetMs,
        double BytesPerUpdate, int AllocationBudget, bool Passed);
}

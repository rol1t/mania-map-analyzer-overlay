using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

internal sealed class LazerPlayMsdCalculator
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private readonly object _sync = new();
    private TaskCompletionSource _changed = NewSignal();
    private CalculatorState _state = new(0, null);
    private TaskCompletionSource<CalculatorReply>? _completion;
    private IOException? _failure;

    public bool IsFaulted
    {
        get
        {
            lock (_sync)
            {
                return _failure is not null;
            }
        }
    }

    public async Task<LazerPlayMsdResult?> CalculateAsync(LazerPlayMsdInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<CalculatorReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            if (_failure is { } failure)
            {
                throw failure;
            }
            if (_completion is not null)
            {
                throw new InvalidOperationException("The calculator already has an active job.");
            }

            var request = new CalculatorRequest(input.SimfileDifficulty, input.ChartOnly, input.IncludeTimeline, input.Client,
                input.RawBeatmap, input.Accuracy, input.Counts, input.Mods, input.Keys, input.HoldRatio, input.Od, input.Rate, input.Offsets);
            var mode = input.Farm ? "farm" : input.PracticeOnly ? "practice" : "play";
            _completion = completion;
            Publish(new CalculatorJob(mode, request));
        }

        try
        {
            var reply = await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (reply.Error is { } error)
            {
                throw error;
            }
            return reply.Result;
        }
        finally
        {
            lock (_sync)
            {
                _completion = null;
                Publish(null);
            }
        }
    }

    public async Task<CalculatorState> NextAsync(long after, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changed;
            lock (_sync)
            {
                if (_state.Revision != after)
                {
                    return _state;
                }
                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public bool TryComplete(long revision, JsonElement reply)
    {
        TaskCompletionSource<CalculatorReply>? completion;
        lock (_sync)
        {
            completion = revision == _state.Revision ? _completion : null;
        }
        if (completion is null)
        {
            return false;
        }

        if (reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("result", out var result))
        {
            try
            {
                var rating = result.ValueKind == JsonValueKind.Object &&
                    (result.TryGetProperty("chart", out _) || result.TryGetProperty("practice", out _))
                    ? result.Deserialize<LazerPlayMsdResult>(_json) : null;
                return completion.TrySetResult(new(rating));
            }
            catch (JsonException exception)
            {
                // Callers skip a chart or play on InvalidOperationException and keep the calculator running.
                return completion.TrySetResult(new(null,
                    new InvalidOperationException("The local calculator returned an invalid rating.", exception)));
            }
        }

        var message = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("error", out var error) &&
            error.ValueKind == JsonValueKind.String && error.GetString() == "unavailable"
            ? "Could not load the packaged MinaCalc worker or its modules."
            : "MinaCalc could not rate the requested chart or play.";
        return completion.TrySetResult(new(null, new InvalidOperationException(message)));
    }

    public void Abort(string reason)
    {
        lock (_sync)
        {
            _failure ??= new IOException(reason);
            _completion?.TrySetResult(new(null, _failure));
        }
    }

    private void Publish(CalculatorJob? job)
    {
        _state = new(_state.Revision + 1, job);
        var changed = _changed;
        _changed = NewSignal();
        changed.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record CalculatorReply(LazerPlayMsdResult? Result, Exception? Error = null);
}

internal sealed record CalculatorState(long Revision, CalculatorJob? Job);
internal sealed record CalculatorJob(string Mode, CalculatorRequest Input);
internal sealed record CalculatorRequest(string? SimfileDifficulty, bool ChartOnly, bool IncludeTimeline, string Client, string Beatmap,
    double Accuracy, int[] Counts, string[] Mods, int KeyCount, double HoldRatio, double? Od, double Rate, double?[]? Offsets);

internal sealed record PracticeChartData(double[]? Skills, VibroInfo? Vibro, double? Msd = null, ScrollVelocityInfo? ScrollVelocity = null,
    FarmVariant[]? Farm = null, double? HoldRatio = null);
internal sealed record FarmVariant(double Rate, double Stars, int Objects, int Holds, string? Rc, string? Ln, double HoldRatio, PracticeChartData Data);
internal sealed record LocalLazerChart(int Keys, double HoldRatio, LocalChartRating Rating,
    DifficultyTimelineSnapshot? RiceTimeline = null, DifficultyTimelineSnapshot? LnTimeline = null, VibroInfo? Vibro = null);
internal sealed record LazerPlayMsdResult(double? Msd, bool UsedReplay, LocalLazerChart? Chart = null,
    EtternaScoreSsr? Profile = null, PracticeChartData? Practice = null);

internal sealed record LazerPlayMsdInput(string RawBeatmap, double Accuracy, int[] Counts, string[] Mods, int Keys,
    double HoldRatio, double? Od, double Rate, double?[]? Offsets, bool ChartOnly = false, bool PracticeOnly = false, string Client = "lazer", string? SimfileDifficulty = null, bool Farm = false, bool IncludeTimeline = false);

internal sealed record LocalChartRating(IReadOnlyList<ManiaMapAnalyzerOverlay.Core.Analysis.SkillMetric> Skills, IReadOnlyList<ManiaMapAnalyzerOverlay.Core.Analysis.RankEstimate> Ranks);

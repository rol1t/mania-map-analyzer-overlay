using System.Diagnostics;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class OverlayTiming
{
    private readonly Timing _dispatch = new();
    private readonly Timing _script = new();
    private readonly Timing _serialize = new();
    private long _bytes;

    internal static OverlayTiming? Create() => Environment.GetEnvironmentVariable("MMA_OVERLAY_METRICS") == "1" ? new() : null;

    internal void ObserveDispatch(long start) => _dispatch.Record(start);

    internal void ObserveSerialization(long start, string json)
    {
        _serialize.Record(start);
        _bytes += Encoding.UTF8.GetByteCount(json);
    }

    internal async Task TrackScriptAsync(Task script, long start)
    {
        try
        {
            await script;
        }
        finally
        {
            _script.Record(start);
        }
    }

    internal void WriteSummary() => AppLogger.Info("Local overlay timings", FormattableString.Invariant(
        $"source=local; externalAnalytics=false; JSON bytes={_bytes}; dispatcher {_dispatch}; serialization {_serialize}; JavaScript {_script}."));

    private sealed class Timing
    {
        private int _count;
        private double _total;
        private double _maximum;

        internal void Record(long start)
        {
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            _count++;
            _total += ms;
            _maximum = Math.Max(_maximum, ms);
        }

        public override string ToString() => FormattableString.Invariant(
            $"n={_count}, mean={_total / Math.Max(1, _count):F2} ms, max={_maximum:F2} ms");
    }
}

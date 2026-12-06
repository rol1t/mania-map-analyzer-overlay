using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.RealtimeAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;

internal sealed class TosuPlayAccuracy
{
    internal const int MaxPoints = 192;
    private readonly object _sync = new();
    private readonly List<PlayAccuracyPoint> _points = new(MaxPoints);
    private RealtimeTelemetrySample? _lastPlay;
    private PlayAccuracyPoint? _lastPoint;
    private string _sessionId = string.Empty;
    private bool _finished;
    private long _intervalMs = 1000;

    public void Observe(RealtimeTelemetryUpdate telemetry)
    {
        var sample = telemetry.Sample;
        lock (_sync)
        {
            if (sample.Failed || sample.IsReplay || sample.IsSpectating || sample.Mods.Contains("AT") ||
                sample.State is RealtimePlayState.Menu or RealtimePlayState.Replay or RealtimePlayState.Spectating)
            {
                Clear();
                return;
            }

            if (sample.State == RealtimePlayState.Results)
            {
                _finished = true;
                return;
            }

            if (sample.State != RealtimePlayState.Playing)
            {
                return;
            }

            var sessionId = telemetry.Snapshot.SessionId;
            if (_finished || !string.Equals(sessionId, _sessionId, StringComparison.Ordinal))
            {
                Clear();
                _sessionId = sessionId;
            }

            _lastPlay = sample;
            if (sessionId.Length == 0 || sample.MapTimeMs < 0 || sample.Judgements.Total <= 0 ||
                sample.Accuracy is not (>= 0 and <= 1) || sample.MapTimeMs <= _lastPoint?.TimeMs)
            {
                return;
            }

            _lastPoint = new PlayAccuracyPoint(sample.MapTimeMs, sample.Accuracy.Value);
            if (_points.Count == 0 || _lastPoint.TimeMs - _points[^1].TimeMs >= _intervalMs)
            {
                if (_points.Count == MaxPoints - 1)
                {
                    var kept = 1;
                    for (var index = 2; index < _points.Count; index += 2)
                    {
                        _points[kept++] = _points[index];
                    }

                    _points.RemoveRange(kept, _points.Count - kept);
                    _intervalMs *= 2;
                }

                _points.Add(_lastPoint);
            }
        }
    }

    public ImmutableArray<PlayAccuracyPoint> ReadResult(BeatmapIdentity beatmap, DateTimeOffset capturedAt)
    {
        lock (_sync)
        {
            if (_lastPlay is null || _lastPoint is null || !IsSameChart(beatmap, _lastPlay) ||
                capturedAt < _lastPlay.ReceivedAt ||
                (!_finished && capturedAt - _lastPlay.ReceivedAt > TimeSpan.FromMinutes(2)))
            {
                return [];
            }

            var points = _points.ToImmutableArray();
            if (points[^1].TimeMs != _lastPoint.TimeMs)
            {
                points = points.Add(_lastPoint);
            }

            return points.Length > 1 ? points : [];
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            Clear();
        }
    }

    private void Clear()
    {
        _points.Clear();
        _lastPlay = null;
        _lastPoint = null;
        _sessionId = string.Empty;
        _finished = false;
        _intervalMs = 1000;
    }

    private static bool IsSameChart(BeatmapIdentity chart, RealtimeTelemetrySample sample)
    {
        if (!string.IsNullOrEmpty(chart.Hash) && !string.IsNullOrEmpty(sample.BeatmapHash))
        {
            return chart.Hash.Equals(sample.BeatmapHash, StringComparison.OrdinalIgnoreCase);
        }

        return chart.Id is not ("" or "0" or "-1") && chart.Id.Equals(sample.BeatmapId, StringComparison.Ordinal);
    }
}

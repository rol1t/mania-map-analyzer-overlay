using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;

internal sealed class EtternaBeatmapSource(string? etternaRoot = null) : IAsyncDisposable
{
    private static readonly Uri _endpoint = new("ws://127.0.0.1:24061/ws");
    private const int MaximumFrameBytes = 16 * 1024 * 1024;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly string? _etternaRoot = etternaRoot ?? Environment.GetEnvironmentVariable("MMA_ETTERNA_ROOT");
    private TosuBeatmapSnapshot? _current;
    private volatile bool _connected;
    private bool _playing;
    private bool _showingResult;
    private Task? _listener;

    internal bool IsConnected => _connected;

    public TosuBeatmapSnapshot? Current => Volatile.Read(ref _current);

    public void Start() => _listener ??= ListenAsync(_shutdown.Token);

    public async Task<TosuBeatmapSnapshot> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_etternaRoot is not null && Path.IsPathFullyQualified(_etternaRoot))
        {
            await ImportPendingAsync(Path.Combine(_etternaRoot, "Save"), cancellationToken).ConfigureAwait(false);
        }
        if (Current is not { } etterna)
        {
            throw new InvalidOperationException("Etterna has not selected a chart.");
        }

        var live = await ReadResultAsync(etterna, "ManiaOverlayResult.txt", true, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _showingResult, live.FinalMsd is not null);
        if (live.FinalMsd is not null || etterna.EtternaResultKey is null)
        {
            return live;
        }
        return await ReadResultAsync(etterna, $"ManiaOverlayLast-{etterna.EtternaResultKey}.txt", false, cancellationToken)
            .ConfigureAwait(false);
    }

    public JsonElement? ReadGameplay()
    {
        var chart = Current;
        if (chart is null)
        {
            return null;
        }

        var (name, number) = Volatile.Read(ref _showingResult) ? ("Results", 7) :
            Volatile.Read(ref _playing) ? ("Playing", 2) : ("SongSelect", 5);
        return JsonSerializer.SerializeToElement(new
        {
            client = "etterna",
            state = new
            {
                name,
                number
            },
            beatmap = new
            {
                id = chart.Identity.Id,
                hash = chart.Identity.Hash,
                rate = chart.Rate
            },
            mods = new
            {
                rate = chart.Rate
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_listener is not null)
        {
            await _listener.ConfigureAwait(false);
        }

        _shutdown.Dispose();
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        var reportedConnectionError = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            try
            {
                await socket.ConnectAsync(_endpoint, cancellationToken).ConfigureAwait(false);
                _connected = true;
                reportedConnectionError = false;
                await ReceiveAsync(socket, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (WebSocketException exception)
            {
                if (!reportedConnectionError)
                {
                    AppLogger.Debug("Connecting to Etterna bridge", exception.Message);
                    reportedConnectionError = true;
                }
            }
            catch (InvalidDataException exception)
            {
                AppLogger.Warning("Reading Etterna bridge", exception.Message, exception);
            }
            finally
            {
                _connected = false;
                Volatile.Write(ref _current, null);
                Volatile.Write(ref _playing, false);
                Volatile.Write(ref _showingResult, false);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task ReceiveAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            if (message.Length + part.Count > MaximumFrameBytes)
            {
                throw new InvalidDataException("Etterna bridge message exceeds the size limit.");
            }

            message.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage)
            {
                continue;
            }

            try
            {
                if (part.MessageType == WebSocketMessageType.Text)
                {
                    using var frame = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                    ApplyFrame(frame.RootElement);
                }
            }
            catch (JsonException exception)
            {
                AppLogger.Warning("Reading Etterna bridge", exception.Message, exception);
            }

            message.SetLength(0);
        }
    }

    internal void ApplyFrame(JsonElement frame)
    {
        var payload = Property(frame, "payload");
        switch (ReadString(frame, "type"))
        {
            case "state":
                var etterna = Property(Property(payload, "sources"), "etterna");
                Volatile.Write(ref _playing, Property(etterna, "playing").ValueKind == JsonValueKind.True);
                if (Property(etterna, "alive").ValueKind == JsonValueKind.False)
                {
                    Volatile.Write(ref _current, null);
                }

                break;
            case "song" when ReadString(payload, "source") == "etterna":
                Volatile.Write(ref _current, ReadChart(payload));
                Volatile.Write(ref _showingResult, false);
                break;
        }
    }

    private static TosuBeatmapSnapshot? ReadChart(JsonElement payload)
    {
        var raw = ReadString(payload, "rawText");
        var metadata = Property(payload, "meta");
        var difficulty = ReadString(metadata, "difficulty");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var rateValue = Property(Property(payload, "modData"), "speedRate");
        var rateText = rateValue.ValueKind == JsonValueKind.Number ? rateValue.GetRawText() :
            rateValue.ValueKind == JsonValueKind.String ? rateValue.GetString() ?? string.Empty : string.Empty;
        var rate = TryNumber(rateText, out var speed) && speed > 0 ? speed : 1;
        var identity = ReadString(payload, "identity");
        var version = ReadString(metadata, "version");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity + "\n" + difficulty + "\n" + raw)));
        return new TosuBeatmapSnapshot(
            new BeatmapIdentity("etterna-" + hash[..16], hash),
            raw,
            new TosuBeatmapMetadata
            {
                Artist = ReadString(metadata, "artist"),
                Title = ReadString(metadata, "title"),
                Version = version,
                Mode = "mania"
            },
            rate,
            ImmutableArray<string>.Empty,
            DateTimeOffset.UtcNow)
        {
            EtternaDifficulty = difficulty,
            EtternaResultKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))) + "-" +
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(version)))
        };
    }

    private static async Task ImportPendingAsync(string save, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(save))
        {
            return;
        }
        try
        {
            var pending = Directory.GetFiles(save, "ManiaOverlayPending-*.txt");
            if (pending.Length == 0)
            {
                return;
            }
            // Only one reader may compare/replace a chart's last play at a time.
            using var gate = new FileStream(Path.Combine(save, "ManiaOverlayImport.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            foreach (var path in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var file = new FileInfo(path);
                if (!file.Exists || file.Length is <= 0 or > 4096)
                {
                    continue;
                }
                var lines = await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false);
                if (lines.Length != 8 || !Regex.IsMatch(lines[6], @"\A[0-9A-F]{64}-[0-9A-F]{64}\z") ||
                    file.Name != $"ManiaOverlayPending-{lines[7]}.txt" ||
                    !TryNumber(lines[3], out var rate) || rate <= 0 ||
                    !TryNumber(lines[4], out var accuracy) || accuracy is <= 0 or > 1 ||
                    !TryNumber(lines[5], out var rating) || rating <= 0)
                {
                    continue;
                }

                var last = new FileInfo(Path.Combine(save, $"ManiaOverlayLast-{lines[6]}.txt"));
                if (last.Exists && last.LastWriteTimeUtc > file.LastWriteTimeUtc)
                {
                    File.Delete(path);
                }
                else
                {
                    // Same-volume rename acknowledges this play only after it is durable.
                    File.Move(path, last.FullName, overwrite: true);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Debug("Importing pending Etterna plays", exception.Message);
        }
    }

    private async Task<TosuBeatmapSnapshot> ReadResultAsync(TosuBeatmapSnapshot chart, string name, bool live, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_etternaRoot) || !Path.IsPathFullyQualified(_etternaRoot))
        {
            return chart;
        }

        var file = new FileInfo(Path.Combine(_etternaRoot, "Save", name));
        try
        {
            if (!file.Exists || file.Length is <= 0 or > 4096 || live && file.LastWriteTimeUtc < chart.CapturedAt.UtcDateTime.AddSeconds(-3))
            {
                return chart;
            }

            var lines = await File.ReadAllLinesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
            return ApplyResult(chart, lines, live, file.LastWriteTimeUtc);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Debug("Reading Etterna result", exception.Message);
            return chart;
        }
    }

    internal static TosuBeatmapSnapshot ApplyResult(TosuBeatmapSnapshot chart, string[] lines, bool live = true, DateTimeOffset? playedAt = null)
    {
        if (lines.Length is not (6 or 7 or 8) || lines.Length >= 7 && lines[6] != chart.EtternaResultKey ||
            lines[0] != chart.Metadata.Title || lines[1] != chart.Metadata.Artist ||
            lines[2] != chart.EtternaDifficulty || !TryNumber(lines[3], out var rate) || rate <= 0 || live && Math.Abs(rate - chart.Rate) > 0.0001 ||
            !TryNumber(lines[4], out var accuracy) || accuracy is <= 0 or > 1 ||
            !TryNumber(lines[5], out var rating) || rating <= 0)
        {
            return chart;
        }

        return chart with
        {
            FinalAccuracy = accuracy,
            FinalPlayedAt = playedAt,
            FinalRate = rate,
            FinalMsd = rating
        };
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string ReadString(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? string.Empty : string.Empty;
}

using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

internal sealed class LazerBeatmapFeed
{
    internal const string PortVariable = "OSU_WEBSOCKET_SERVER_PORT";
    private const int MaxMessageBytes = 128 * 1024;
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    internal Func<bool>? CanProbe
    {
        get; init;
    }
    internal Func<bool>? TryAccept
    {
        get; init;
    }
    internal Uri Endpoint { get; init; } = new($"ws://127.0.0.1:{GetPort()}/");

    public async Task RunAsync(Action<LazerFeedState> publish, CancellationToken cancellationToken)
    {
        var transitions = new LazerFeedTransitions(publish);
        var reportedDisconnect = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            if (CanProbe?.Invoke() != false)
            {
                using var socket = new ClientWebSocket();
                socket.Options.Proxy = null;
                var accepted = false;
                try
                {
                    using var connecting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    connecting.CancelAfter(PollInterval);
                    await socket.ConnectAsync(Endpoint, connecting.Token).ConfigureAwait(false);
                    accepted = TryAccept?.Invoke() != false;
                    if (accepted)
                    {
                        reportedDisconnect = false;
                        await ReceiveAsync(socket, transitions.Publish, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is WebSocketException or IOException or OperationCanceledException)
                {
                    if (!reportedDisconnect)
                    {
                        AppLogger.Debug("Connecting to osu!lazer WebSocket", exception.Message);
                        reportedDisconnect = true;
                    }
                }

                transitions.Publish(new(false, null, false));
                if (accepted)
                {
                    started = Stopwatch.GetTimestamp();
                }
            }

            var delay = PollInterval - Stopwatch.GetElapsedTime(started);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static int GetPort() =>
        int.TryParse(Environment.GetEnvironmentVariable(PortVariable), out var port) && port is >= 1 and <= 65535 ? port : 49727;

    private static async Task ReceiveAsync(ClientWebSocket socket, Action<LazerFeedState> publish, CancellationToken cancellationToken)
    {
        var latest = new LazerFeedState(true, null, false);
        publish(latest);
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open)
        {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (frame.MessageType != WebSocketMessageType.Text || message.Length + frame.Count > MaxMessageBytes)
            {
                return;
            }

            message.Write(buffer, 0, frame.Count);
            if (!frame.EndOfMessage)
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                var next = ApplyMessage(latest, document.RootElement);
                if (latest != next)
                {
                    latest = next;
                    publish(latest);
                }
            }
            catch (JsonException exception)
            {
                AppLogger.Debug("Reading osu!lazer WebSocket message", exception.Message);
            }
            finally
            {
                message.SetLength(0);
            }
        }
    }

    internal static bool SupportsMods(IEnumerable<string> mods) =>
        mods.All(static mod => mod is "NM" or "DT" or "NC" or "HT" or "DC" or "HD" or "FL" or "FI" or "MR" or "NF" or "SD" or "PF");

    internal static LazerFeedState ApplyMessage(LazerFeedState state, JsonElement message) =>
        Text(message, "type") switch
        {
            "BeatmapStateWebSocketMessage" => state with { Map = ReadMap(message) },
            "UserActivityWebSocketMessage" => state with { IsPlaying = Text(message, "status") is "InSoloGame" or "InMultiplayerGame" },
            _ => state
        };

    private static LazerSelection? ReadMap(JsonElement message)
    {
        var beatmap = Property(message, "beatmap");
        if (Integer(message, "ruleset_id") != 3 || beatmap.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var metadata = Property(beatmap, "metadata");
        var mapId = Text(beatmap, "status") == "LocallyModified" ? 0 : Integer(beatmap, "beatmap_id") ?? 0;
        var setId = Integer(beatmap, "beatmapset_id") ?? 0;
        var modList = Property(message, "mods");
        var (rate, mods) = ReadMods(modList);
        var bpm = Number(beatmap, "bpm");
        var difficulty = Property(beatmap, "difficulty");
        var beatmapHash = Text(beatmap, "beatmap_hash");
        var beatmapSnapshot = new BeatmapSnapshot
        {
            Id = mapId > 0 ? mapId.ToString(CultureInfo.InvariantCulture) : beatmapHash,
            SetId = setId > 0 ? setId.ToString(CultureInfo.InvariantCulture) : string.Empty,
            Title = Text(metadata, "title"),
            Artist = Text(metadata, "artist"),
            Mapper = Text(metadata, "author"),
            Version = Text(beatmap, "difficulty_name"),
            BpmLabel = bpm is > 0 ? bpm.Value.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty,
            OverallDifficulty = Number(difficulty, "overall_difficulty")
        };
        return new(beatmapSnapshot, mapId, rate, Number(beatmap, "star_rating"),
            SupportsMods(mods), beatmapHash, string.Join(',', mods), ReadModSettingsKey(modList), ModsKnown(modList));
    }

    internal static (double Rate, string[] Mods) ReadMods(JsonElement modList)
    {
        var rate = 1d;
        var mods = new List<string>();
        if (modList.ValueKind == JsonValueKind.Array)
        {
            foreach (var mod in modList.EnumerateArray())
            {
                var acronym = Text(mod, "acronym");
                if (acronym.Length == 0 || acronym == "NM")
                {
                    continue;
                }

                mods.Add(acronym);
                rate *= acronym switch
                {
                    "DT" or "NC" => Number(Property(mod, "settings"), "speed_change") ?? 1.5,
                    "HT" or "DC" => Number(Property(mod, "settings"), "speed_change") ?? 0.75,
                    _ => 1
                };
            }
        }

        mods.Sort(StringComparer.Ordinal);
        return (rate, mods.ToArray());
    }

    internal static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var child) ? child : default;

    internal static bool ModsKnown(JsonElement modList) => modList.ValueKind == JsonValueKind.Array &&
        modList.EnumerateArray().All(mod => Text(mod, "acronym").Length > 0);

    internal static string? ReadModSettingsKey(JsonElement modList)
    {
        if (modList.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var settings = new List<string>();
        foreach (var mod in modList.EnumerateArray())
        {
            var acronym = Text(mod, "acronym");
            var values = Property(mod, "settings");
            if (acronym is "" or "NM" || values.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            foreach (var field in values.EnumerateObject())
            {
                // Playback speed already has its own normalized identity field.
                if (field.Name == "speed_change" && acronym is ("DT" or "NC" or "HT" or "DC"))
                {
                    continue;
                }
                settings.Add(JsonSerializer.Serialize(new[] { acronym, field.Name, CanonicalValue(field.Value) }));
            }
        }
        return settings.Count == 0 ? null : string.Join(',', settings.Order(StringComparer.Ordinal));

        static string CanonicalValue(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Object => "{" + string.Join(',', value.EnumerateObject().OrderBy(field => field.Name, StringComparer.Ordinal)
                .Select(field => JsonSerializer.Serialize(field.Name) + ":" + CanonicalValue(field.Value))) + "}",
            JsonValueKind.Array => "[" + string.Join(',', value.EnumerateArray().Select(CanonicalValue)) + "]",
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number.ToString("G29", CultureInfo.InvariantCulture),
            JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
            _ => value.GetRawText()
        };
    }

    internal static string Text(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } child ? child.GetString() ?? string.Empty : string.Empty;

    internal static int? Integer(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.Number } child && child.TryGetInt32(out var number) ? number : null;

    internal static double? Number(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.Number } child && child.TryGetDouble(out var number) && double.IsFinite(number)
            ? number : null;
}

internal sealed record LazerSelection(BeatmapSnapshot Beatmap, int OnlineId, double Rate, double? Stars, bool SupportedMods,
    string BeatmapHash = "", string ModKey = "", string? ModSettingsKey = null, bool ModsKnown = true);

internal sealed record LazerFeedState(bool Connected, LazerSelection? Map, bool IsPlaying);

internal sealed class LazerFeedTransitions(Action<LazerFeedState> publish)
{
    private LazerFeedState? _previous;

    internal void Publish(LazerFeedState state)
    {
        if (state != _previous)
        {
            _previous = state;
            publish(state);
        }
    }
}

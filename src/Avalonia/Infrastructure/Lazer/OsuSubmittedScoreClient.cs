using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using static ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer.LazerBeatmapFeed;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

internal sealed class OsuSubmittedScoreClient(HttpMessageHandler handler, OsuScoreCredentials credentials) : IDisposable
{
    private static readonly TimeSpan[] _pollDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(13)];
    private readonly HttpClient _http = new(handler) { BaseAddress = new("https://osu.ppy.sh/"), Timeout = TimeSpan.FromSeconds(10) };
    private string? _token;
    private DateTimeOffset _tokenExpires;

    public OsuSubmittedScoreClient(OsuScoreCredentials credentials)
        : this(new HttpClientHandler { AllowAutoRedirect = false }, credentials) { }

    public async Task ValidateAsync(CancellationToken cancellationToken)
    {
        using var response = await GetAsync(RecentScoresPath(), cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<OsuSubmittedScore?> FindAsync(LazerCompletedPlay play, ISet<long> seen, CancellationToken cancellationToken)
    {
        var retryAfter = TimeSpan.Zero;
        foreach (var delay in _pollDelays)
        {
            await Task.Delay(delay > retryAfter ? delay : retryAfter, cancellationToken).ConfigureAwait(false);
            try
            {
                using var response = await GetAsync(RecentScoresPath(), cancellationToken).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retry = response.Headers.RetryAfter;
                    retryAfter = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : TimeSpan.FromMinutes(1));
                    continue;
                }

                response.EnsureSuccessStatusCode();
                retryAfter = TimeSpan.Zero;
                var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
                if (FindMatchingScore(data, credentials.UserId, play, seen) is { } score)
                {
                    return score;
                }
            }
            catch (HttpRequestException exception) when (exception.StatusCode is null or >= HttpStatusCode.InternalServerError)
            {
                AppLogger.Debug("Waiting for submitted osu! score", exception.Message);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                AppLogger.Debug("Waiting for submitted osu! score", "The scores request timed out.");
            }
        }

        return null;
    }

    public async Task<byte[]> GetBeatmapAsync(int id, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(FormattableString.Invariant($"osu/{id}"),
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return await ReadFileAsync(response, 4 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]?> GetReplayAsync(long scoreId, CancellationToken cancellationToken)
    {
        var path = FormattableString.Invariant($"api/v2/scores/{scoreId}/download");
        // A newly submitted score can be listed before its replay arrives.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var response = await GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return null;
            }
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                return await ReadFileAsync(response, 8 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
            }
            if (attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), cancellationToken).ConfigureAwait(false);
            }
        }
        return null;
    }

    internal static OsuSubmittedScore? FindMatchingScore(JsonElement list, int userId, LazerCompletedPlay play, ISet<long> seen)
    {
        if (list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        OsuSubmittedScore? match = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var item in list.EnumerateArray())
        {
            if (Property(item, "id") is not { ValueKind: JsonValueKind.Number } idValue || !idValue.TryGetInt64(out var id) ||
                id <= 0 || seen.Contains(id) || Integer(item, "user_id") != userId || Integer(item, "ruleset_id") != 3 ||
                Integer(item, "beatmap_id") != play.Map.OnlineId || Property(item, "passed").ValueKind != JsonValueKind.True ||
                (Property(item, "legacy_score_id") is { ValueKind: JsonValueKind.Number } legacy && legacy.TryGetInt64(out var legacyId) && legacyId > 0) ||
                Number(item, "accuracy") is not (> 0 and <= 1 and var accuracy) ||
                Property(item, "ended_at") is not { ValueKind: JsonValueKind.String } endValue || !endValue.TryGetDateTimeOffset(out var end) ||
                end < play.StartedAt || end > play.EndedAt.AddSeconds(10))
            {
                continue;
            }

            var (rate, mods) = ReadMods(Property(item, "mods"));
            if (Math.Abs(rate - play.Map.Rate) > 0.000001 || string.Join(',', mods) != play.Map.ModKey ||
                Property(item, "statistics") is not { ValueKind: JsonValueKind.Object } stats)
            {
                continue;
            }

            var judgements = new TosuScoreJudgements(Integer(stats, "perfect") ?? 0, Integer(stats, "great") ?? 0,
                Integer(stats, "good") ?? 0, Integer(stats, "ok") ?? 0, Integer(stats, "meh") ?? 0, Integer(stats, "miss") ?? 0);
            var distance = Math.Abs((end - play.EndedAt).TotalSeconds);
            if (judgements.Total <= 0 || distance >= bestDistance)
            {
                continue;
            }

            bestDistance = distance;
            match = new(id, end, accuracy, rate, mods, judgements, Text(Property(item, "beatmap"), "checksum"),
                Property(item, "has_replay").ValueKind == JsonValueKind.True);
        }

        return match;
    }

    internal static bool MatchesBeatmapHash(string actual, string reported) => reported.Length != 32 ||
        actual.Equals(reported, StringComparison.OrdinalIgnoreCase);

#pragma warning disable CA5351 // osu! identifies beatmap revisions with MD5.
    internal static string BeatmapChecksum(byte[] beatmap) => Convert.ToHexString(MD5.HashData(beatmap));
#pragma warning restore CA5351

    private string RecentScoresPath() => FormattableString.Invariant(
        $"api/v2/users/{credentials.UserId}/scores/recent?mode=mania&limit=8&include_fails=0&legacy_only=0");

    private async Task<HttpResponseMessage> GetAsync(string path, CancellationToken cancellationToken)
    {
        if (_token is null || _tokenExpires <= DateTimeOffset.UtcNow)
        {
            using var response = await _http.PostAsJsonAsync("oauth/token", new
            {
                client_id = credentials.ClientId,
                client_secret = credentials.ClientSecret,
                grant_type = "client_credentials",
                scope = "public"
            }, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            _token = Text(data, "access_token");
            if (string.IsNullOrWhiteSpace(_token) || Integer(data, "expires_in") is not (> 0 and var lifetime))
            {
                throw new InvalidDataException("osu! API returned no usable access token.");
            }

            _tokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, lifetime - 30));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.UserAgent.ParseAdd("ManiaMapAnalyzerOverlay/2.6");
        request.Headers.Add("x-api-version", "20220705");
        var result = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (result.StatusCode == HttpStatusCode.Unauthorized)
        {
            _token = null;
        }

        return result;
    }

    private static async Task<byte[]> ReadFileAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (data.Length + read > limit)
            {
                throw new InvalidDataException("The osu! API file exceeded the supported size.");
            }

            data.Write(buffer, 0, read);
        }

        return data.ToArray();
    }

    public void Dispose() => _http.Dispose();
}

internal sealed record LazerCompletedPlay(LazerSelection Map, DateTimeOffset StartedAt, DateTimeOffset EndedAt);

internal sealed record OsuSubmittedScore(long Id, DateTimeOffset EndedAt, double Accuracy, double Rate, string[] Mods,
    TosuScoreJudgements Judgements, string BeatmapHash, bool HasReplay);

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed partial class ManiaTrackerChartRatings : IDisposable
{
    internal const string ProviderName = "ManiaTracker API";
    private static readonly TimeSpan _cacheLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMinutes(1);
    private static readonly Lazy<CacheState> _appCache =
        new(() => new CacheState(AppPaths.ManiaTrackerCacheDirectory, TimeProvider.System));
    private readonly HttpClient _httpClient;
    private readonly string? _key;
    private readonly CacheState _cache;

    public ManiaTrackerChartRatings()
        : this(new HttpClientHandler { AllowAutoRedirect = false }, ManiaTrackerApiKey.Read(),
            _appCache.Value)
    {
    }

    internal ManiaTrackerChartRatings(HttpMessageHandler handler, string? key, string? cacheDirectory = null,
        TimeProvider? clock = null)
        : this(handler, key, new CacheState(cacheDirectory, clock ?? TimeProvider.System))
    {
    }

    private ManiaTrackerChartRatings(HttpMessageHandler handler, string? key, CacheState cache)
    {
        _cache = cache;
        _key = key?.Trim();
        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.mania-tracker.com/api/public/v1/"),
            Timeout = TimeSpan.FromSeconds(2)
        };
    }

    public bool Enabled => !string.IsNullOrWhiteSpace(_key);

    public async Task<AnalysisSnapshot> ApplyAsync(
        TosuBeatmapSnapshot chart,
        AnalysisSnapshot analysis,
        CancellationToken cancellationToken)
    {
        if (!Enabled ||
            !int.TryParse(chart.Identity.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            chart.Rate is < 0.5 or > 2 || !SupportsMods(chart.Mods))
        {
            return analysis;
        }

        var result = await GetChartAsync(id, chart.Rate, cancellationToken).ConfigureAwait(false);
        return result.Rating is { } rating
            ? analysis with
            {
                Difficulty = analysis.Difficulty with
                {
                    Keys = result.Keys ?? analysis.Difficulty.Keys,
                    LnPercent = result.LnPercent ?? analysis.Difficulty.LnPercent,
                    MsdProvider = ProviderName
                },
                Skills = rating.Skills,
                Ranks = rating.Ranks
            }
            : analysis;
    }

    internal static bool SupportsMods(IEnumerable<string> mods) =>
        mods.All(static mod => mod is
            "NM" or "DT" or "NC" or "HT" or "DC" or "HD" or "FL" or "FI" or "MR" or "NF" or "SD" or "PF");

    internal async Task<ChartResult> GetChartAsync(int id, double rate, CancellationToken cancellationToken)
    {
        // Treat equivalent decimal rates from the game and score API as the same request.
        rate = Math.Round(rate, 6);
        await _cache.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _cache.Clock.GetUtcNow();
            var lookup = (id, rate);
            var path = _cache.GetPath(id, rate);
            if (await _cache.TryReadAsync(lookup, path, now, cancellationToken).ConfigureAwait(false) is { } cached)
            {
                return cached.Rating is null ? cached : cached with
                {
                    StatusKey = "tracker.cached"
                };
            }

            if (!Enabled)
            {
                return new(null, null, null, "tracker.key_missing");
            }

            if (_cache.RetryAfter > now)
            {
                return new(null, null, null, "tracker.rate_limited", _cache.RetryAfter);
            }

            var result = await ReadAsync(id, rate, cancellationToken).ConfigureAwait(false);
            if (result.StatusKey == "tracker.rate_limited")
            {
                return result with
                {
                    RetryAt = _cache.RetryAfter
                };
            }
            if (result.StatusKey == "tracker.request_failed")
            {
                result = result with
                {
                    RetryAt = _cache.Clock.GetUtcNow() + _retryDelay
                };
            }
            if (result.StatusKey != "tracker.key_rejected")
            {
                await _cache.StoreAsync(lookup, path, result, cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            _cache.Gate.Release();
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    private async Task<ChartResult> ReadAsync(int id, double rate, CancellationToken cancellationToken)
    {
        var query = rate == 1 ? string.Empty : "?rates=" + rate.ToString("G", CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"beatmaps/{id}{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var now = _cache.Clock.GetUtcNow();
                    var retry = response.Headers.RetryAfter;
                    var retryAt = retry?.Date ?? (now + (retry?.Delta ?? _retryDelay));
                    _cache.RetryAfter = retryAt > now ? retryAt : now + _retryDelay;
                }

                AppLogger.Debug("Reading Mania Tracker chart", $"Chart {id} returned HTTP {(int)response.StatusCode}.");
                var status = (int)response.StatusCode switch
                {
                    401 or 403 => "tracker.key_rejected",
                    404 => "tracker.chart_unavailable",
                    429 => "tracker.rate_limited",
                    _ => "tracker.request_failed"
                };
                return new(null, null, null, status);
            }

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            if (Number(Property(body, "beatmapId")) != id)
            {
                return new(null, null, null, "tracker.request_failed");
            }

            int? keys = Number(Property(body, "keyCount")) is >= 1 and <= 18 and var count ? (int)count : null;
            double? lnPercent = Number(Property(body, "lnShare")) is >= 0 and <= 1 and var share ? share * 100 : null;
            var rating = ParseRating(body, rate);
            return new(rating, keys, lnPercent, rating is null ? "tracker.chart_unavailable" : "tracker.ready");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException ||
            exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Debug("Reading Mania Tracker chart", exception.Message);
            return new(null, null, null, "tracker.request_failed");
        }
    }

    internal static Rating? ParseRating(JsonElement chart, double rate)
    {
        var sevenKeys = Number(Property(chart, "keyCount")) == 7;
        if (rate != 1)
        {
            var rates = Property(chart, "rates");
            if (rates.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            chart = rates.EnumerateArray().FirstOrDefault(entry =>
                Number(Property(entry, "rate")) is double value && Math.Abs(value - rate) < 0.000001);
        }

        var msd = Property(chart, "msd");
        if (Number(Property(msd, "Overall")) is null)
        {
            return null;
        }

        var skills = new List<SkillMetric>();
        foreach (var field in msd.EnumerateObject())
        {
            if (Number(field.Value) is double value && value >= 0)
            {
                skills.Add(new SkillMetric
                {
                    Id = "skills." + field.Name.ToLowerInvariant(),
                    Label = field.Name,
                    Value = value,
                    ValueLabel = value.ToString("0.00", CultureInfo.InvariantCulture),
                    NormalizedValue = Math.Clamp(value / 50, 0, 1)
                });
            }
        }

        List<RankEstimate> ranks = [];
        AddRank(Property(chart, "dan"), true, ranks);
        AddRank(Property(chart, "secondaryDan"), false, ranks);
        return new Rating(sevenKeys ? SevenKeySkills.Select(skills, trackerSlots: true) : skills, ranks);
    }

    private static void AddRank(JsonElement rank, bool primary, List<RankEstimate> ranks)
    {
        var family = String(Property(rank, "family"));
        var label = String(Property(rank, "label"));
        if (family is not ("rc" or "ln") || string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        ranks.Add(new RankEstimate
        {
            SystemId = family + "-dan",
            Label = family == "rc" ? "RC DAN" : "LN DAN",
            Value = label,
            NumericValue = Number(Property(rank, "value")),
            IsPrimary = primary
        });
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    private static double? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : null;

    private static string? String(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal sealed record Rating(IReadOnlyList<SkillMetric> Skills, IReadOnlyList<RankEstimate> Ranks);

    internal sealed record ChartResult(Rating? Rating, int? Keys, double? LnPercent, string StatusKey,
        DateTimeOffset? RetryAt = null);
}

using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed class ManiaTrackerChartRatings : IDisposable
{
    private readonly HttpClient _httpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://api.mania-tracker.com/api/public/v1/"),
        Timeout = TimeSpan.FromSeconds(2)
    };
    private readonly string? _key = Environment.GetEnvironmentVariable("MANIA_TRACKER_KEY")?.Trim();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (int Id, double Rate)? _lastLookup;
    private DateTimeOffset _lastLookupAt;
    private Rating? _lastRating;

    public bool Enabled => !string.IsNullOrWhiteSpace(_key);

    public async Task<AnalysisSnapshot> ApplyAsync(
        TosuBeatmapSnapshot chart,
        AnalysisSnapshot analysis,
        CancellationToken cancellationToken)
    {
        if (!Enabled ||
            !int.TryParse(chart.Identity.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            chart.Rate is < 0.5 or > 2 || chart.Mods.Any(static mod => mod is not
                ("NM" or "DT" or "NC" or "HT" or "DC" or "HD" or "FL" or "FI" or "MR" or "NF" or "SD" or "PF")))
        {
            return analysis;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var lookup = (id, chart.Rate);
            if (_lastLookup != lookup || DateTimeOffset.UtcNow - _lastLookupAt > TimeSpan.FromMinutes(1))
            {
                _lastRating = await ReadAsync(id, chart.Rate, cancellationToken).ConfigureAwait(false);
                _lastLookup = lookup;
                _lastLookupAt = DateTimeOffset.UtcNow;
            }

            return _lastRating is { } rating
                ? analysis with
                {
                    Difficulty = analysis.Difficulty with
                    {
                        MsdProvider = "Mania Tracker"
                    },
                    Skills = rating.Skills,
                    Ranks = rating.Ranks
                }
                : analysis;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _gate.Dispose();
    }

    private async Task<Rating?> ReadAsync(int id, double rate, CancellationToken cancellationToken)
    {
        var query = rate == 1 ? string.Empty : "?rates=" + rate.ToString("G", CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"beatmaps/{id}{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                AppLogger.Debug("Reading Mania Tracker chart", $"Chart {id} returned HTTP {(int)response.StatusCode}.");
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            return Number(Property(body, "beatmapId")) == id ? ParseRating(body, rate) : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException ||
            exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            AppLogger.Debug("Reading Mania Tracker chart", exception.Message);
            return null;
        }
    }

    internal static Rating? ParseRating(JsonElement chart, double rate)
    {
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
        return new Rating(skills, ranks);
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
}

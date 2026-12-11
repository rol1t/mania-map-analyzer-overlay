using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal readonly record struct AttemptConditions(string Client, int Keys, int RateTicks, string Mods, string? SettingsKey)
{
    // Same four-decimal resolution as the profile's rate buckets. The actual rate,
    // rather than a nominal HT/DT value, distinguishes custom speeds.
    internal const int NormalRate = 10000;

    internal static AttemptConditions? For(Play play) => play.Replay is { ModsKnown: true } replay
        ? Create(replay.Source, play.Keys, play.Rate, replay.Mods, replay.ModSettingsKey)
        : null;

    internal static AttemptConditions? Create(string? source, int? keys, double? rate, string? mods, string? settingsKey = null)
    {
        var client = ClientKey(source);
        if (client is null || keys is not > 0 || rate is not > 0 || rate > int.MaxValue / (double)NormalRate || !double.IsFinite(rate.Value))
        {
            return null;
        }
        var ticks = (int)Math.Round(rate.Value * NormalRate, MidpointRounding.AwayFromZero);
        if (ticks == 0 || mods is null)
        {
            return null;
        }

        settingsKey = string.IsNullOrWhiteSpace(settingsKey) ? null : settingsKey;
        if (string.IsNullOrWhiteSpace(mods) || mods.Equals("NM", StringComparison.OrdinalIgnoreCase))
        {
            return new(client, keys.Value, ticks, "", settingsKey);
        }

        var tokens = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var token in mods.ToUpperInvariant().Split([',', '+', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // Nightcore and Daycore affect the audio; keep their underlying speed mods.
            var mod = token switch
            {
                "NC" => "DT",
                "DC" => "HT",
                _ => token
            };
            switch (mod)
            {
                case "NM":
                    break;
                case "DA" when settingsKey is not null:
                case "DT" or "HT" or "HD" or "FL" or "FI" or "MR" or "NF" or "SD" or "PF" or "V2" or "CL" or "HR" or "EZ":
                    tokens.Add(mod);
                    break;
                default:
                    // An unrecorded setting or mod cannot be evidence for this variant.
                    return null;
            }
        }
        if (tokens.Contains("DT") && tokens.Contains("HT"))
        {
            return null;
        }
        if (tokens.Contains("PF"))
        {
            tokens.Remove("SD");
        }
        return new(client, keys.Value, ticks, string.Join(',', tokens), settingsKey);
    }

    internal static string? ClientKey(string? source) =>
        string.Equals(source, "lazer", StringComparison.OrdinalIgnoreCase) ? "lazer" :
        string.Equals(source, "stable", StringComparison.OrdinalIgnoreCase) ? "stable" :
        string.Equals(source, "etterna", StringComparison.OrdinalIgnoreCase) ? "etterna" : null;
}

internal readonly record struct AttemptVariant(string Revision, AttemptConditions Conditions)
{
    internal static AttemptVariant? For(Play play) => Create(play.Replay?.ChartHash, play.Replay?.BeatmapMd5, AttemptConditions.For(play));

    internal static AttemptVariant? Create(string? hash, string? md5, AttemptConditions? conditions) =>
        conditions is { } known && RevisionKey(hash, md5) is { } revision ? new(revision, known) : null;

    internal static string? RevisionKey(string? hash, string? md5) => IsHash(md5, 32) ? NormalizeHash(md5) : NormalizeHash(hash);

    internal static string? NormalizeHash(string? hash) =>
        string.IsNullOrWhiteSpace(hash) || hash == "0" ? null : hash.Trim().ToUpperInvariant();

    internal static bool IsHash(string? value, int length)
    {
        if (value?.Length != length)
        {
            return false;
        }
        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }
        return true;
    }
}

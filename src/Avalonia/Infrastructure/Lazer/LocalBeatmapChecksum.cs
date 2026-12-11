using System.Security.Cryptography;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

internal static class LocalBeatmapChecksum
{
    internal static bool MatchesBeatmapHash(string actual, string reported) => reported.Length != 32 ||
        actual.Equals(reported, StringComparison.OrdinalIgnoreCase);

#pragma warning disable CA5351 // osu! identifies beatmap revisions with MD5.
    internal static string BeatmapChecksum(byte[] beatmap) => Convert.ToHexString(MD5.HashData(beatmap));
#pragma warning restore CA5351
}

internal sealed record LazerCompletedPlay(LazerSelection Map, DateTimeOffset StartedAt, DateTimeOffset EndedAt);

internal sealed record OsuSubmittedScore(long Id, DateTimeOffset EndedAt, double Accuracy, double Rate, string[] Mods,
    TosuScoreJudgements Judgements, string BeatmapHash, bool HasReplay, string? ModSettingsKey = null, bool ModsKnown = true);

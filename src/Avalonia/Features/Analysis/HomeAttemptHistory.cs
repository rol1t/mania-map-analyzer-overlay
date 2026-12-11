using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal readonly record struct AttemptSummary(Play? Latest = null, Play? Previous = null, Play? BestAccuracy = null,
    Play? BestMsd = null, Play? OtherConditions = null, int AttemptCount = 0, int PassedCount = 0, bool ConditionsKnown = false,
    Play? LatestOnChart = null)
{
    internal bool HasPass => PassedCount > 0;
    internal double? BestRelevantAccuracy => BestAccuracy is null ? null : AttemptOutcomes.AchievementAccuracy(BestAccuracy);

    internal AttemptAchievement Achievement => HasPass
        ? BestAccuracy is null ? AttemptAchievement.Passed : AttemptOutcomes.Achievement(BestAccuracy)
        : Latest is null ? AttemptAchievement.Unknown : AttemptOutcomes.Achievement(Latest);

    internal AttemptGoal Goal => !ConditionsKnown || Achievement == AttemptAchievement.Cleared ? AttemptGoal.None
        : HasPass ? AttemptGoal.Clear : AttemptGoal.Pass;

    internal double? PointsToClear => Goal == AttemptGoal.Clear && BestRelevantAccuracy is { } accuracy
        ? (AttemptOutcomes.ClearAccuracy(BestAccuracy!) - accuracy) * 100
        : null;
}

/// <summary>
/// Immutable index of attempts for one player and library. Display and recommendation lookups
/// probe only the selected revision and its verified aliases.
/// </summary>
internal sealed class HomeAttemptHistory
{
    private static readonly ConditionalWeakTable<IReadOnlyList<Play>,
        ConcurrentDictionary<(string Player, LocalLibrary Library), Lazy<HomeAttemptHistory>>> _cache = new();

    private readonly Dictionary<AttemptVariant, AttemptBucket> _variants;
    private readonly Dictionary<(string Revision, string Client, int Keys), Play> _latestByChart = [];
    private readonly Dictionary<string, string?> _md5BySha = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _shaByMd5 = new(StringComparer.Ordinal);
    private readonly HashSet<string> _clearedRevisions = new(StringComparer.Ordinal);
    private readonly string _player;
    private readonly LocalLibrary _library;

    internal static HomeAttemptHistory For(IReadOnlyList<Play> archive, string player, LocalLibrary library) =>
        _cache.GetValue(archive, static _ => new()).GetOrAdd((player.ToUpperInvariant(), library),
            key => new(() => new HomeAttemptHistory(archive, key.Player, key.Library))).Value;

    internal HomeAttemptHistory(IEnumerable<Play> archive, string player, LocalLibrary library)
    {
        _player = player;
        _library = library;
        var records = archive as IReadOnlyCollection<Play> ?? archive.ToArray();
        foreach (var play in records)
        {
            if (play.Replay is not { } replay || !library.Includes(replay.Source) ||
                !string.Equals(replay.Player, player, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // These aliases reflect a checksum validated against the same source file
            // when the replay was archived. A shared online ID alone is not evidence.
            if (AttemptVariant.IsHash(replay.ChartHash, 64) && AttemptVariant.IsHash(replay.BeatmapMd5, 32))
            {
                var sha = AttemptVariant.NormalizeHash(replay.ChartHash)!;
                var md5 = AttemptVariant.NormalizeHash(replay.BeatmapMd5)!;
                AddAlias(_md5BySha, sha, md5);
                AddAlias(_shaByMd5, md5, sha);
            }
        }
        var replayIds = new HashSet<(string Client, Guid Id)>();
        var grouped = new Dictionary<AttemptVariant, List<Play>>();
        foreach (var play in records)
        {
            if (play.Replay is not { } replay || !library.Includes(replay.Source) ||
                !string.Equals(replay.Player, player, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var client = AttemptConditions.ClientKey(replay.Source);
            if (AttemptOutcomes.Achievement(play) == AttemptAchievement.Cleared &&
                Canonicalize(AttemptVariant.RevisionKey(replay.ChartHash, replay.BeatmapMd5)) is { } clearedRevision)
            {
                _clearedRevisions.Add(clearedRevision);
            }

            var revision = Canonicalize(AttemptVariant.NormalizeHash(replay.ChartHash) ??
                (AttemptVariant.IsHash(replay.BeatmapMd5, 32) ? AttemptVariant.NormalizeHash(replay.BeatmapMd5) : null));
            if (client is not null && play.Keys is > 0 && revision is not null)
            {
                var key = (revision, client, play.Keys.Value);
                if (IsNewer(play, _latestByChart.GetValueOrDefault(key)))
                {
                    _latestByChart[key] = play;
                }
            }

            if (AttemptConditions.For(play) is { } conditions &&
                (replay.Id == Guid.Empty || replayIds.Add((conditions.Client, replay.Id))))
            {
                if (revision is not null)
                {
                    var variant = new AttemptVariant(revision, conditions);
                    if (!grouped.TryGetValue(variant, out var variants))
                    {
                        variants = [];
                        grouped.Add(variant, variants);
                    }
                    variants.Add(play);
                }
            }
        }
        _variants = grouped.ToDictionary(group => group.Key, group => new AttemptBucket(group.Value));
    }

    internal AttemptSummary Read(LocalGameFrame? frame, string? player)
    {
        if (frame is not { HasSelectedMap: true } || !_library.Includes(frame.View.GameClient) ||
            !string.Equals(player, _player, StringComparison.OrdinalIgnoreCase))
        {
            return default;
        }

        var (hash, checksum) = FrameRevision(frame);
        var difficulty = frame.View.Difficulty;
        return Read(hash, checksum, frame.View.GameClient, difficulty.Keys,
            frame.ConditionsKnown ? difficulty.ChartRate : null, difficulty.ChartMods, frame.ModSettingsKey);
    }

    internal AttemptSummary Read(InstalledChart chart, double rate, string? mods)
    {
        var client = _library == LocalLibrary.Etterna ? "etterna" : chart.FromStable ? "stable" : "lazer";
        return Read(chart.Hash, chart.Md5, client, chart.Keys, rate, mods);
    }

    internal AttemptVariant? CanonicalVariant(string? hash, string? checksum, AttemptConditions? conditions)
    {
        if (conditions is not { } known || Revisions(hash, checksum).First is not { } revision)
        {
            return null;
        }

        // Prefer the verified file digest for repeat evidence. Old rows saved
        // before MD5 backfill still share that digest with newer rows.
        var sha = _shaByMd5.GetValueOrDefault(revision);
        return new(sha ?? revision, known);
    }

    internal bool HasClear(InstalledChart chart)
    {
        var (first, second) = Revisions(chart.Hash, chart.Md5);
        return first is not null && _clearedRevisions.Contains(first) ||
            second is not null && _clearedRevisions.Contains(second);
    }

    internal AttemptSummary Read(string? hash, string? checksum, string? client, int? keys, double? rate,
        string? mods, string? settingsKey = null)
    {
        var (first, second) = Revisions(hash, checksum);
        if (first is null || AttemptConditions.ClientKey(client) is not { } source || keys is not > 0 || !_library.Includes(source))
        {
            return default;
        }

        var conditions = AttemptConditions.Create(source, keys, rate, mods, settingsKey);
        var latestOnChart = Newest(_latestByChart.GetValueOrDefault((first, source, keys.Value)),
            second is null ? null : _latestByChart.GetValueOrDefault((second, source, keys.Value)));
        var (a, b) = Find(first, second, conditions);
        var latest = Newest(a?.Latest, b?.Latest);
        if (latest is null)
        {
            return new(OtherConditions: latestOnChart, ConditionsKnown: conditions.HasValue, LatestOnChart: latestOnChart);
        }

        var previous = Newest(a?.Before(latest.CapturedAt), b?.Before(latest.CapturedAt));
        return new(latest, previous,
            Best(a?.BestAccuracy, b?.BestAccuracy, AttemptOutcomes.AchievementAccuracy),
            Best(a?.BestMsd, b?.BestMsd, static play => play.Msd),
            AttemptCount: (a?.Count ?? 0) + (b?.Count ?? 0),
            PassedCount: (a?.PassedCount ?? 0) + (b?.PassedCount ?? 0), ConditionsKnown: true, LatestOnChart: latestOnChart);
    }

    internal Play? LatestFor(LocalGameFrame? frame, string? player) => Read(frame, player).Latest;

    internal Play? PreviousFor(LocalGameFrame? frame, string? player, Play current)
    {
        if (frame is not { HasSelectedMap: true, ConditionsKnown: true } || !_library.Includes(frame.View.GameClient) ||
            !string.Equals(player, _player, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(current.Replay?.Player, _player, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var difficulty = frame.View.Difficulty;
        var conditions = AttemptConditions.Create(frame.View.GameClient, difficulty.Keys, difficulty.ChartRate, difficulty.ChartMods, frame.ModSettingsKey);
        if (conditions is null || AttemptConditions.For(current) != conditions)
        {
            return null;
        }
        var (hash, checksum) = FrameRevision(frame);
        var (first, second) = Revisions(hash, checksum);
        var currentRevision = Canonicalize(AttemptVariant.NormalizeHash(current.Replay?.ChartHash));
        if (currentRevision is null || currentRevision != first && currentRevision != second)
        {
            return null;
        }
        var (a, b) = Find(first, second, conditions);
        return Newest(a?.Before(current.CapturedAt), b?.Before(current.CapturedAt));
    }

    private static (string? Hash, string? Checksum) FrameRevision(LocalGameFrame frame)
    {
        var hash = frame.FileHash;
        var id = frame.View.Beatmap.Id;
        if (hash is null && frame.View.GameClient == "etterna" && id.StartsWith("etterna-", StringComparison.OrdinalIgnoreCase))
        {
            hash = id["etterna-".Length..];
        }
        return (hash, frame.BeatmapChecksum);
    }

    private (AttemptBucket? First, AttemptBucket? Second) Find(string? first, string? second, AttemptConditions? conditions) =>
        conditions is not { } known ? (null, null) :
        (first is null ? null : _variants.GetValueOrDefault(new(first, known)),
            second is null ? null : _variants.GetValueOrDefault(new(second, known)));

    private (string? First, string? Second) Revisions(string? hash, string? checksum)
    {
        var primary = AttemptVariant.NormalizeHash(hash);
        var alternate = AttemptVariant.NormalizeHash(checksum);
        var canonical = Canonicalize(primary ?? alternate);
        var alternative = Canonicalize(alternate);
        if (primary is null || alternate is null || canonical == alternative)
        {
            return (canonical, null);
        }
        // A verified frame or catalogue can bridge older records which contain
        // only one checksum. Reject contradictory digests in the same domain.
        if (AttemptVariant.IsHash(primary, 64) && AttemptVariant.IsHash(alternate, 32) &&
            (!_md5BySha.TryGetValue(primary, out var knownMd5) || knownMd5 == alternate) &&
            (!_shaByMd5.TryGetValue(alternate, out var knownSha) || knownSha == primary))
        {
            return (canonical, alternative);
        }
        return (canonical, null);
    }

    private string? Canonicalize(string? hash)
    {
        if (hash is null || _shaByMd5.TryGetValue(hash, out var sha) &&
            (sha is null || _md5BySha.GetValueOrDefault(sha) != hash))
        {
            return null;
        }
        return _md5BySha.TryGetValue(hash, out var md5) && md5 is not null && _shaByMd5.GetValueOrDefault(md5) == hash
            ? md5 : hash;
    }

    private static void AddAlias(Dictionary<string, string?> aliases, string from, string to)
    {
        if (!aliases.TryAdd(from, to) && aliases[from] != to)
        {
            aliases[from] = null;
        }
    }

    private static bool IsNewer(Play play, Play? other) => other is null || play.CapturedAt > other.CapturedAt ||
        play.CapturedAt == other.CapturedAt && play.Replay!.Id.CompareTo(other.Replay!.Id) > 0;

    private static Play? Newest(Play? a, Play? b) => a is not null && IsNewer(a, b) ? a : b;

    private static Play? Best(Play? a, Play? b, Func<Play, double?> value)
    {
        if (a is null || b is null)
        {
            return a ?? b;
        }
        var comparison = Nullable.Compare(value(a), value(b));
        return comparison == 0 ? Newest(a, b) : comparison > 0 ? a : b;
    }

    private sealed class AttemptBucket
    {
        private readonly Play[] _plays;
        internal Play Latest => _plays[^1];
        internal Play? BestAccuracy
        {
            get;
        }
        internal Play? BestMsd
        {
            get;
        }
        internal int Count => _plays.Length;
        internal int PassedCount
        {
            get;
        }

        internal AttemptBucket(List<Play> plays)
        {
            _plays = plays.OrderBy(play => play.CapturedAt).ThenBy(play => play.Replay!.Id).ToArray();
            foreach (var play in _plays)
            {
                if (play.Passed != true)
                {
                    continue;
                }
                PassedCount++;
                if (AttemptOutcomes.AchievementAccuracy(play).HasValue)
                {
                    BestAccuracy = Best(BestAccuracy, play, AttemptOutcomes.AchievementAccuracy);
                }
                if (play.Msd is > 0 && double.IsFinite(play.Msd.Value))
                {
                    BestMsd = Best(BestMsd, play, static attempt => attempt.Msd);
                }
            }
        }

        internal Play? Before(DateTimeOffset cutoff)
        {
            var low = 0;
            var high = _plays.Length;
            while (low < high)
            {
                var mid = low + (high - low) / 2;
                if (_plays[mid].CapturedAt < cutoff)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }
            return low == 0 ? null : _plays[low - 1];
        }
    }
}

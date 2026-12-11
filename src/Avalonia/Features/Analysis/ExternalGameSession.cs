using System.Globalization;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal static class ExternalGameSession
{
    internal static async Task WatchAsync(LocalGame game, PlayMsdHistory history, Action<LocalGameFrame> publish,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, CancellationToken token, string? gameRoot = null,
        bool automaticHistory = true, string? automaticOwner = null, bool personalize = true)
    {
        using var replayChanges = new ReplayFileChanges();
        await using var stableReader = new WindowsStableReader();
        var started = DateTimeOffset.Now;
        var client = game.ToString().ToLowerInvariant();
        var profile = new LocalPracticeProfile();
        ExternalHistory? library = null;
        StableLibrary? stable = null;
        string? stableRoot = null;
        (long, DateTime)? chartStamp = null;
        HashSet<ExternalAttempt>? known = null;
        string? stamp = null, owner = null;
        long revision = -1, sequence = 0;
        PlayMsdHistory.PlayResult? last = null;
        (string? Key, double Rate, bool Live, bool Playing, bool Connected, long Revision, string? Player)? shown = null;
        await using var bridge = game == LocalGame.Etterna ? new EtternaBeatmapSource(gameRoot) : null;
        bridge?.Start();
        string? lastStatus = null;
        void Send(AnalysisSnapshot snapshot, string status, bool connected, string? fileHash = null, bool pending = false, bool playing = false)
        {
            lastStatus = status;
            string? artwork = null;
            if (fileHash is not null && library is not null)
            {
                artwork = game == LocalGame.Stable ? library.StableCharts.GetValueOrDefault(fileHash)?.File :
                    library.EtternaCharts.GetValueOrDefault(fileHash) is { } chart ? HomeCatalog.Artwork(chart) : null;
            }
            publish(LocalGameSession.BuildFrame(new(connected, null, playing), snapshot, status, ++sequence, pending, client, fileHash, artwork));
        }
        while (!token.IsCancellationRequested)
        {
            try
            {
                var stableWindow = game == LocalGame.Stable
                    ? WindowsStableWindow.Read(gameRoot ?? Environment.GetEnvironmentVariable("MMA_STABLE_ROOT")) : null;
                var stableSelection = game == LocalGame.Stable ? await stableReader.ReadAsync(stableWindow).ConfigureAwait(false) : null;
                var root = gameRoot ?? LocalGames.Root(game, stableWindow?.Root);
                if (root is null && game == LocalGame.Stable)
                {
                    if (lastStatus != "tracker.waiting_lazer")
                    {
                        Send(new(), "tracker.waiting_lazer", false);
                    }
                    shown = null;
                    await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                    continue;
                }
                if (root is null)
                {
                    throw new DirectoryNotFoundException(LocalGames.Name(game));
                }
                IEnumerable<ExternalAttempt>? observed = null;
                if (game == LocalGame.Stable)
                {
                    if (stable is null || stableRoot != root)
                    {
                        stable = new(root);
                        stableRoot = root;
                        chartStamp = null;
                        known = null;
                        replayChanges.Reset();
                    }
                    var current = StableLibrary.FileStamp(Path.Combine(root, "osu!.db"));
                    if (library is null || chartStamp != current)
                    {
                        library = new ExternalHistory(stable.ReadCharts(token));
                        chartStamp = current;
                        shown = null;
                    }
                    if (automaticHistory)
                    {
                        var scores = replayChanges.Read(stable, token);
                        if (scores.Count > 0 || known is null)
                        {
                            observed = scores.Where(s => automaticOwner is null || string.Equals(s.Player, automaticOwner, StringComparison.OrdinalIgnoreCase))
                                .Select(s => new ExternalAttempt(s.Player, s.At, s.Hash, s));
                        }
                    }
                }
                else
                {
                    var nextStamp = EtternaFingerprint(root);
                    if (library is null || stamp != nextStamp)
                    {
                        library = new ExternalHistory(game, root, token);
                        observed = library.Attempts;
                        stamp = nextStamp;
                        shown = null;
                    }
                }
                if (observed is not null)
                {
                    var baseline = known is null;
                    known ??= new(AttemptIdentity.Instance);
                    var fresh = new List<ExternalAttempt>();
                    var current = game == LocalGame.Etterna ? new HashSet<ExternalAttempt>(AttemptIdentity.Instance) : known;
                    foreach (var attempt in observed)
                    {
                        if (!known.TryGetValue(attempt, out var prior))
                        {
                            if (!baseline || attempt.PlayedAt >= started)
                            {
                                fresh.Add(attempt);
                            }
                        }
                        else if (attempt.Stable is not null && attempt.Stable != prior.Stable)
                        {
                            current.Remove(prior);
                            if (attempt.PlayedAt >= started)
                            {
                                fresh.Add(attempt);
                            }
                        }
                        current.Add(attempt);
                    }
                    known = current;
                    if (fresh.Count > 0)
                    {
                        var imported = await library.ImportAsync(fresh, history, calculate, null, token).ConfigureAwait(false);
                        if (imported.Skipped > 0)
                        {
                            AppLogger.Debug("Offline score import", $"{imported.Skipped} results without a usable installed chart.");
                        }
                    }
                }
                var nextRevision = PlayMsdHistory.ArchiveRevision;
                var currentOwner = history.Player;
                if (stableWindow is null && (revision != nextRevision || currentOwner != owner))
                {
                    var archive = await history.ReadArchiveAsync(token).ConfigureAwait(false);
                    var candidates = archive.Where(p => p.Replay?.Source == client).ToArray();
                    var names = candidates.Select(p => p.Replay!.Player).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                    var selected = currentOwner ?? (names.Length == 1 ? names[0] : null);
                    last = candidates.Where(p => string.Equals(p.Replay!.Player, selected, StringComparison.OrdinalIgnoreCase)).MaxBy(p => p.CapturedAt);
                    revision = nextRevision;
                    owner = currentOwner;
                }
                string? key = last?.Replay?.ChartHash;
                var rate = last?.Rate ?? 1;
                var live = false;
                if (stableWindow is not null)
                {
                    key = stableSelection?.Hash ?? (stableSelection is null && stableWindow.Title is { } title ? library.FindTitle(title) : null);
                    rate = 1;
                    live = stableSelection?.Hash is not null || stableSelection is null && stableWindow.Title is not null;
                }
                else if (game == LocalGame.Etterna && LocalSelection(root) is { } local)
                {
                    key = local.Key;
                    rate = local.Rate;
                    live = true;
                }
                else if (bridge?.Current is { } selection)
                {
                    var diff = (selection.EtternaDifficulty ?? "").Replace("Difficulty_", "", StringComparison.OrdinalIgnoreCase);
                    key = library.FindTitle($"{selection.Metadata.Artist} – {selection.Metadata.Title} [{diff}]");
                    rate = selection.Rate;
                    live = true;
                }

                var connected = stableWindow is not null || live || bridge?.IsConnected == true;
                var playing = stableSelection?.Playing == true;
                var display = (key, rate, live, playing, connected, nextRevision, currentOwner);
                if (shown != display)
                {
                    var snapshot = key is null ? null : await ResolveAsync(game, root, library, key, rate, history, profile, calculate, token,
                        stableWindow is not null && live && key != shown?.Key ? map => Send(map, "tracker.loading", true, key, pending: true, playing: playing) : null,
                        personalize).ConfigureAwait(false);
                    if (!live && game == LocalGame.Stable && snapshot is not null && last?.Replay is { } replay)
                    {
                        snapshot = snapshot with
                        {
                            Difficulty = snapshot.Difficulty with
                            {
                                ChartMods = replay.Mods
                            }
                        };
                    }
                    Send(snapshot ?? new(), snapshot is null ? live ? "practice.unknown_chart" : stableWindow is not null ? "practice.stable_menu" : "practice.external_wait" :
                        live ? game == LocalGame.Stable ? "practice.stable_preview" : "practice.external_live" : "practice.external_last", connected, key, playing: playing);
                    shown = display;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                if (lastStatus != "practice.external_missing")
                {
                    AppLogger.Warning("Reading the offline game library", ex.Message);
                    Send(new(), "practice.external_missing", false);
                }
                shown = null;
            }
            await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
        }
    }

    internal static (string Key, double Rate)? LocalSelection(string root)
    {
        var path = Path.Combine(root, "Save", "ManiaOverlaySelection.txt");
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > 256 || DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromSeconds(10))
        {
            return null;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var key = reader.ReadLine();
        if (key is not { Length: 41 } || key[0] != 'X' || !key[1..].All(Uri.IsHexDigit) ||
            !double.TryParse(reader.ReadLine(), NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) || !double.IsFinite(rate) || rate <= 0)
        {
            return null;
        }

        return (key, rate);
    }
    private sealed class AttemptIdentity : IEqualityComparer<ExternalAttempt>
    {
        internal static readonly AttemptIdentity Instance = new();
        private static (string Player, string Chart, long Time, string? Key, int Mods, int Score) Key(ExternalAttempt a) =>
            (a.Player, a.ChartKey, a.PlayedAt.UtcTicks, a.Etterna?.ScoreKey, a.Stable?.Mods ?? 0, a.Stable?.Score ?? 0);
        public bool Equals(ExternalAttempt? x, ExternalAttempt? y) => x is not null && y is not null && Key(x) == Key(y);
        public int GetHashCode(ExternalAttempt obj) => Key(obj).GetHashCode();
    }

    // Directory mtimes alone miss writes that complete after an .osr file has been created.
    private sealed class ReplayFileChanges : IDisposable
    {
        private readonly Dictionary<string, FileSystemWatcher> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new();
        private readonly HashSet<string> _paths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private bool _rescan = true;
        private int _restart;

        internal IReadOnlyList<StableScore> Read(StableLibrary library, CancellationToken token)
        {
            var paths = Take(library.ReplayDirectories);
            try
            {
                return library.ReadScoreChanges(paths, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
            {
                RequestRescan();
                throw;
            }
        }

        private string[]? Take(string[] directories)
        {
            if (Interlocked.Exchange(ref _restart, 0) != 0)
            {
                Reset();
            }
            foreach (var dir in directories)
            {
                if (!Directory.Exists(dir))
                {
                    if (_folders.Remove(dir, out var removed))
                    {
                        removed.Dispose();
                        RequestRescan();
                    }
                }
                else if (!_folders.ContainsKey(dir))
                {
                    var watch = new FileSystemWatcher(dir, "*.osr") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
                    watch.Created += Changed;
                    watch.Changed += Changed;
                    watch.Renamed += (_, e) =>
                    {
                        Add(e.OldFullPath);
                        Add(e.FullPath);
                    };
                    watch.Deleted += Changed;
                    watch.Error += (_, _) => Interlocked.Exchange(ref _restart, 1);
                    _folders.Add(dir, watch);
                    try
                    {
                        watch.EnableRaisingEvents = true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        _folders.Remove(dir);
                        watch.Dispose();
                        throw;
                    }
                    RequestRescan();
                }
            }
            lock (_gate)
            {
                var changes = _rescan ? null : _paths.Where(path => directories.Contains(Path.GetDirectoryName(path), _paths.Comparer)).ToArray();
                _paths.Clear();
                _rescan = false;
                return changes;
            }
        }
        private void Changed(object sender, FileSystemEventArgs args) => Add(args.FullPath);
        private void Add(string path)
        {
            lock (_gate)
            {
                if (!_rescan)
                {
                    _paths.Add(path);
                }
            }
        }
        private void RequestRescan()
        {
            lock (_gate)
            {
                _rescan = true;
            }
        }
        internal void Reset()
        {
            foreach (var watcher in _folders.Values)
            {
                watcher.Dispose();
            }
            _folders.Clear();
            RequestRescan();
        }
        public void Dispose() => Reset();
    }

    private static string EtternaFingerprint(string root)
    {
        var dir = Path.Combine(root, "Save", "LocalProfiles");
        var files = (Directory.Exists(dir) ? Directory.GetDirectories(dir).SelectMany(p => new[] { Path.Combine(p, "Etterna.xml"), Path.Combine(p, "Etterna.xml.gz") }) : [])
            .Append(Path.Combine(root, "Cache", "cache.db")).Append(Path.Combine(root, "Cache", "cache.db-wal"));
        return string.Join("|", files.Order(StringComparer.Ordinal).Select(p => File.GetLastWriteTimeUtc(p).Ticks));
    }

    internal static async Task<AnalysisSnapshot?> ResolveAsync(LocalGame game, string root, ExternalHistory lib, string key, double rate,
        PlayMsdHistory history, LocalPracticeProfile profile, Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate, CancellationToken token,
        Action<AnalysisSnapshot>? onSelected = null, bool personalize = true)
    {
        Infrastructure.Lazer.InstalledChart chart;
        TosuBeatmapSnapshot map;
        PracticeChartData? practice;
        LocalLazerChart? rating;
        var native = game == LocalGame.Etterna;
        if (native)
        {
            if (!lib.EtternaCharts.TryGetValue(key, out var entry))
            {
                return null;
            }

            if (rate != 1)
            {
                entry = new EtternaLibrary(root).Charts(token, rate, key).FirstOrDefault();
            }

            if (entry is null)
            {
                return null;
            }

            chart = entry.Chart;
            practice = entry.Data;
            rating = await lib.RateSimfileAsync(entry, rate, calculate, token, includeTimeline: true).ConfigureAwait(false);
            map = new(new("etterna-" + key, key), key, new(), rate, [], DateTimeOffset.UtcNow)
            {
                EtternaDifficulty = key
            };
        }
        else
        {
            if (!lib.StableCharts.TryGetValue(key, out var entry) || await StableLibrary.ReadChartAsync(entry, token).ConfigureAwait(false) is not { } bytes)
            {
                return null;
            }

            chart = entry.Chart;
            var raw = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            var id = chart.OnlineId > 0 ? chart.OnlineId.ToString(CultureInfo.InvariantCulture) : PlayMsdHistory.LocalChartId(raw);
            map = new(new(id, key), raw, new(), rate, [], DateTimeOffset.UtcNow)
            {
                FinalClient = "stable"
            };
            onSelected?.Invoke(new()
            {
                Beatmap = new()
                {
                    Id = id,
                    Title = chart.Title
                },
                Difficulty = new()
                {
                    Keys = chart.Keys,
                    ChartRate = rate,
                    StarRating = chart.Stars
                }
            });
            practice = await PracticeChartCatalog.ReadAsync(key, rate, _ => Task.FromResult<byte[]?>(bytes), calculate, token).ConfigureAwait(false);
            rating = (await calculate(new(raw, 0, [], [], chart.Keys, 0, null, rate, null, ChartOnly: true, Client: "stable", IncludeTimeline: true), token).ConfigureAwait(false))?.Chart;
        }
        var skills = rating?.Rating.Skills ?? [];
        if (native && practice?.Msd is { } overall)
        {
            var axes = new List<SkillMetric>();
            void Add(string label, double value) => axes.Add(new()
            {
                Id = "skills." + label.ToLowerInvariant(),
                Label = label,
                Value = value,
                ValueLabel = value.ToString("0.00", CultureInfo.InvariantCulture),
                NormalizedValue = Math.Clamp(value / 50, 0, 1)
            });
            Add("Overall", overall);
            if (practice.Skills is { Length: 7 } values)
            {
                for (var i = 0; i < 7; i++)
                {
                    Add(EtternaPlayerRating.SkillNames[i], values[i]);
                }
            }

            skills = axes;
        }
        var personal = personalize
            ? await profile.GetAsync(history, token, native ? LocalLibrary.Etterna : LocalLibrary.OsuMania).ConfigureAwait(false)
            : null;
        var estimate = native && chart.Keys == 4 && practice?.Vibro is null ? PracticeAdvisor.Estimate(personal?.Profile, practice?.Skills) : null;
        var snapshot = new AnalysisSnapshot
        {
            Beatmap = new() { Id = map.Identity.Id, Title = chart.Title },
            Skills = skills,
            Ranks = rating?.Rating.Ranks ?? [],
            Difficulty = new()
            {
                Keys = chart.Keys,
                ChartRate = rate,
                StarRating = rate == 1 ? chart.Stars : null,
                StarRatingProvider = chart.Stars.HasValue ? "osu!stable" : "",
                MsdProvider = native ? "Etterna" : chart.Keys == 7 ? "Prism" : "MinaCalc",
                LnPercent = rating?.HoldRatio * 100,
                RiceTimeline = rating?.RiceTimeline,
                LnTimeline = rating?.LnTimeline,
                Timeline = rating?.RiceTimeline,
                Practice = estimate,
                Vibro = practice?.Vibro,
                ScrollVelocity = practice?.ScrollVelocity
            }
        };
        if (native)
        {
            return await history.ApplySavedLocalAsync(map, snapshot, token).ConfigureAwait(false);
        }

        // Stable's selected chart can be known even when its active mods and rate are unverified.
        var selection = LocalGameSession.BuildFrame(new(true, null, false), snapshot, "practice.stable_preview", 0,
            client: "stable", fileHash: chart.Hash);
        var attempts = personal?.History?.Read(selection, personal.Owner);
        return snapshot with
        {
            Difficulty = snapshot.Difficulty with
            {
                PersonalPractice = PracticePersonalization.Describe(attempts, estimate,
                    chart.Keys == 4 ? practice : null, personal?.Profile, practice?.Vibro is null ? skills : null)
            }
        };
    }
}

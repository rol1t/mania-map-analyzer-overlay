using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

internal sealed class LazerLocalReplays : IDisposable
{
    private const int MaxReplayBytes = 8 * 1024 * 1024;
    private const int MaxCandidates = 256;
    private static readonly TimeSpan _retention = TimeSpan.FromMinutes(5);
    private readonly Dictionary<string, DateTimeOffset> _recent = new(StringComparer.Ordinal);
    private readonly FileSystemWatcher? _watcher;

    internal LazerLocalReplays(string directory)
    {
        try
        {
            var files = ResolveFilesDirectory(directory);
            if (!Directory.Exists(files))
            {
                return;
            }

            _watcher = new(files)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            _watcher.Created += OnFileChanged;
            _watcher.Changed += OnFileChanged;
            _watcher.Renamed += OnFileChanged;
            _watcher.Error += (_, e) => AppLogger.Debug("Watching osu!lazer replay files", e.GetException().Message);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _watcher?.Dispose();
            _watcher = null;
            AppLogger.Debug("Watching osu!lazer replay files", exception.Message);
        }
    }

    internal static string DefaultStorage()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataDirectory = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) :
            OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support") :
            Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".local", "share");
        var storage = Path.Combine(dataDirectory, "osu");
        if (OperatingSystem.IsMacOS() && !Directory.Exists(storage))
        {
            var oldStorage = Path.Combine(home, ".local", "share", "osu");
            if (Directory.Exists(oldStorage))
            {
                return oldStorage;
            }
        }
        if (OperatingSystem.IsLinux() && !Directory.Exists(storage))
        {
            var flatpak = Path.Combine(home, ".var", "app", "sh.ppy.osu", "data", "osu");
            if (Directory.Exists(flatpak))
            {
                return flatpak;
            }
        }
        return storage;
    }

    internal static LazerLocalReplays Open() => new(DefaultStorage());

    internal static string ResolveFilesDirectory(string defaultStorage)
    {
        var file = Path.Combine(defaultStorage, "storage.ini");
        if (File.Exists(file))
        {
            try
            {
                foreach (var line in File.ReadLines(file))
                {
                    var entry = line.Split('=', 2, StringSplitOptions.TrimEntries);
                    if (entry is ["FullPath", var path] && Path.IsPathFullyQualified(path) &&
                        Directory.Exists(Path.Combine(path, "files")))
                    {
                        return Path.Combine(path, "files");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLogger.Debug("Reading osu!lazer storage location", exception.Message);
            }
        }

        return Path.Combine(defaultStorage, "files");
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        var filename = Path.GetFileName(e.FullPath);
        if (filename.Length != 64 || !filename.All(Uri.IsHexDigit))
        {
            return;
        }

        lock (_recent)
        {
            _recent[e.FullPath] = DateTimeOffset.UtcNow;
            if (_recent.Count > MaxCandidates)
            {
                _recent.Remove(_recent.MinBy(entry => entry.Value).Key);
            }
        }
    }

    internal async IAsyncEnumerable<StableOsrReplay> ReadCandidatesAsync(string checksum,
        DateTimeOffset startedAt, DateTimeOffset endedAt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string[] files;
        lock (_recent)
        {
            var cutoff = DateTimeOffset.UtcNow - _retention;
            foreach (var file in _recent.Where(entry => entry.Value < cutoff).Select(entry => entry.Key).ToArray())
            {
                _recent.Remove(file);
            }
            files = _recent.Where(entry => entry.Value >= startedAt.AddSeconds(-2))
                .OrderByDescending(entry => entry.Value).Select(entry => entry.Key).ToArray();
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var replay = await ReadReplayAsync(file, checksum, cancellationToken).ConfigureAwait(false);
            if (replay?.Metadata.PlayedAt is { } date && date >= startedAt.AddSeconds(-2) && date <= endedAt.AddSeconds(10))
            {
                yield return replay;
            }
        }
    }

    internal static async Task<StableOsrReplay?> ReadReplayAsync(string path, string checksum, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096, useAsync: true);
            var header = new byte[39];
            var length = stream.Length;
            if (length < header.Length || length > MaxReplayBytes)
            {
                return null;
            }

            await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            // Mania mode, lazer version, and a 32-character osu! beatmap checksum string.
            if (header[0] != 3 || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1)) < 30_000_000 ||
                header[5] != 0x0B || header[6] != 32 ||
                !Encoding.ASCII.GetString(header, 7, 32).Equals(checksum, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            stream.Position = 0;
            var bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            return LazerReplayDecoder.Read(bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ReplayAnalysisException)
        {
            AppLogger.Debug("Reading a local osu!lazer replay", exception.Message);
            return null;
        }
    }

    public void Dispose() => _watcher?.Dispose();
}

using System.Text.Json;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed partial class ManiaTrackerChartRatings
{
    private sealed record CachedChart(DateTimeOffset ExpiresAt, ChartResult Result);

    private sealed class CacheState(string? directory, TimeProvider clock)
    {
        private readonly Dictionary<(int Id, double Rate), CachedChart> _entries = [];

        public TimeProvider Clock { get; } = clock;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset RetryAfter
        {
            get; set;
        }

        public string? GetPath(int id, double rate) =>
            directory is null ? null : Path.Combine(directory, FormattableString.Invariant($"{id}-{rate:G}.json"));

        public async Task<ChartResult?> TryReadAsync((int Id, double Rate) lookup, string? path, DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            if (_entries.TryGetValue(lookup, out var cached) && cached.ExpiresAt > now)
            {
                return cached.Result;
            }

            if (path is null)
            {
                return null;
            }

            try
            {
                await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                var entry = await JsonSerializer.DeserializeAsync<CachedChart>(stream, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (entry is { Result.Rating: { Skills: { Count: > 0 }, Ranks: not null } } && entry.ExpiresAt > now)
                {
                    if (entry.Result is { Keys: 7, Rating: { } rating })
                    {
                        var migrated = rating with
                        {
                            Skills = SevenKeySkills.Select(rating.Skills, trackerSlots: true)
                        };
                        entry = entry with
                        {
                            Result = entry.Result with
                            {
                                Rating = migrated
                            }
                        };
                    }
                    Remember(lookup, entry);
                    return entry.Result;
                }
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                AppLogger.Warning("Reading ManiaTracker API cache", path, exception);
            }

            return null;
        }

        public async Task StoreAsync((int Id, double Rate) lookup, string? path, ChartResult result,
            CancellationToken cancellationToken)
        {
            var rated = result.Rating is not null;
            var entry = new CachedChart(result.RetryAt ?? (Clock.GetUtcNow() + (rated ? _cacheLifetime : _retryDelay)), result);
            Remember(lookup, entry);
            if (!rated || directory is null || path is null)
            {
                return;
            }

            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                await using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await JsonSerializer.SerializeAsync(stream, entry, cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warning("Saving ManiaTracker API cache", path, exception);
            }
            finally
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    AppLogger.Debug("Cleaning temporary ManiaTracker API cache file", exception.Message);
                }
            }
        }

        private void Remember((int Id, double Rate) lookup, CachedChart entry)
        {
            _entries[lookup] = entry;
            if (_entries.Count > 256)
            {
                _entries.Remove(_entries.MinBy(static pair => pair.Value.ExpiresAt).Key);
            }
        }
    }
}

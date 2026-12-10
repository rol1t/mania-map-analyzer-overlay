using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Microsoft.Data.Sqlite;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal static class HistoryArtwork
{
    internal static Dictionary<string, string> Load(LocalLibrary library, CancellationToken token)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in library == LocalLibrary.Etterna ? new[] { LocalGame.Etterna } : [LocalGame.Lazer, LocalGame.Stable])
        {
            token.ThrowIfCancellationRequested();
            if (LocalGames.Root(game) is not { } root)
            {
                continue;
            }
            try
            {
                if (game == LocalGame.Lazer)
                {
                    using var lazer = new LazerLibrary(LazerLocalReplays.DefaultStorage());
                    foreach (var chart in lazer.ListPracticeCharts(token))
                    {
                        if (chart.Cover is not null)
                        {
                            result[chart.Hash] = chart.Cover;
                        }
                    }
                }
                else if (game == LocalGame.Stable)
                {
                    foreach (var chart in new StableLibrary(root).ReadCharts(token).Values)
                    {
                        result[chart.Chart.Hash] = chart.File;
                    }
                }
                else
                {
                    using var db = new SqliteConnection(new SqliteConnectionStringBuilder
                    {
                        DataSource = Path.Combine(root, "Cache", "cache.db"),
                        Mode = SqliteOpenMode.ReadOnly,
                        Pooling = false
                    }.ToString());
                    db.Open();
                    using var command = db.CreateCommand();
                    command.CommandText = "SELECT CHARTKEY, STEPFILENAME FROM steps WHERE STEPFILENAME IS NOT NULL";
                    using var rows = command.ExecuteReader();
                    while (rows.Read())
                    {
                        token.ThrowIfCancellationRequested();
                        var path = rows.GetString(1);
                        result[rows.GetString(0)] = Path.IsPathFullyQualified(path) ? path : Path.Combine(root, path.TrimStart('/', '\\'));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or
                ArgumentException or SqliteException or Realms.Exceptions.RealmException)
            {
                AppLogger.Debug("Reading replay gallery artwork", ex.Message);
            }
        }
        return result;
    }
}

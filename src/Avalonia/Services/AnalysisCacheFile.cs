using System.Text.Json;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class AnalysisCacheFile
{
    internal static async Task<T?> ReadAsync<T>(string path, CancellationToken token, bool logErrors = true) where T : class
    {
        try
        {
            if (File.Exists(path))
            {
                await using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            if (logErrors)
            {
                AppLogger.Warning("Reading cached analysis", ex.Message);
            }
        }
        return null;
    }

    internal static async Task WriteAsync<T>(string path, T value, CancellationToken token)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, value, cancellationToken: token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLogger.Warning("Saving cached analysis", ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLogger.Debug("Cleaning the analysis cache", ex.Message);
            }
        }
    }
}

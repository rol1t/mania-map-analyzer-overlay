using System.ComponentModel;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
#if OSU_STABLE_READER
using OsuMemoryDataProvider;
#endif

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal sealed record StableSelection(string? Hash, bool Playing)
{
    internal static StableSelection? FromChecksum(object? checksum, bool playing) =>
        checksum is string { Length: 32 } md5 && md5.All(Uri.IsHexDigit) ? new(md5, playing) : null;
}

internal sealed class WindowsStableReader : IAsyncDisposable
{
#if OSU_STABLE_READER
    private StructuredOsuMemoryReader? _reader;
    private int _processId;
    private DateTime _retryAfter;

    internal async ValueTask<StableSelection?> ReadAsync(WindowsStableWindow? window)
    {
        var processId = OperatingSystem.IsWindows() && window is { IsOnlyStable: true } ? window.ProcessId : 0;
        if (processId != _processId)
        {
            await DisposeAsync().ConfigureAwait(false);
            _processId = processId;
            _retryAfter = default;
        }
        if (processId == 0 || DateTime.UtcNow < _retryAfter)
        {
            return null;
        }
        try
        {
            _reader ??= new StructuredOsuMemoryReader(new("osu!"));
            var fields = _reader.OsuMemoryAddresses;
            if (!_reader.CanRead || !_reader.TryReadProperty(fields.GeneralData, nameof(fields.GeneralData.RawStatus), out var raw) || raw is not int status)
            {
                return null;
            }
            var screen = (OsuMemoryStatus)status;
            if (screen is OsuMemoryStatus.GameShutdownAnimation or OsuMemoryStatus.GameStartupAnimation or OsuMemoryStatus.NotRunning or OsuMemoryStatus.ProcessingBeatmaps)
            {
                return new(null, false);
            }
            return _reader.TryReadProperty(fields.Beatmap, nameof(fields.Beatmap.Md5), out var hash)
                ? StableSelection.FromChecksum(hash, screen == OsuMemoryStatus.Playing) : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Reading the selected osu!stable difficulty", ex.Message);
            await DisposeAsync().ConfigureAwait(false);
            _retryAfter = DateTime.UtcNow.AddSeconds(30);
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var reader = _reader;
        _reader = null;
        if (reader is null)
        {
            return;
        }
        // In 0.12.3 Dispose requests cancellation, then immediately tries to dispose its
        // worker task. The worker checks cancellation at one-second intervals.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                reader.Dispose();
                return;
            }
            catch (InvalidOperationException ex)
            {
                if (attempt == 2)
                {
                    AppLogger.Warning("Stopping the osu!stable map reader", ex.Message);
                    return;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(1100)).ConfigureAwait(false);
            }
        }
    }
#else
    internal ValueTask<StableSelection?> ReadAsync(WindowsStableWindow? window) => ValueTask.FromResult<StableSelection?>(null);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
#endif
}

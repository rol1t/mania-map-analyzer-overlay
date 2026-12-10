using System.Diagnostics;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed record SetupPreparationStatus(PracticeSearchResult? Maps = null, ReplayImportProgress? Plays = null,
    string? MapIssue = null, string? PlayIssue = null, string Phase = "setup.searching")
{
    internal SetupProgressSnapshot Snapshot()
    {
        var issues = (Maps?.Issues ?? default) + (Plays?.Issues ?? default);
        return new(Phase, Maps is { } maps ? new(maps.Done, maps.Total, maps.Done - maps.Skipped, 0, maps.Skipped) : null,
            Plays is { } plays ? new(plays.Done, plays.Total, plays.Processed, plays.Cached, plays.Skipped) : null,
            MapIssue, PlayIssue, issues.Missing, issues.Unsupported, issues.Unreadable);
    }
}

internal sealed class SetupWork(Func<InitialSetup, IProgress<SetupPreparationStatus>, CancellationToken, Task> run)
{
    private CancellationTokenSource? _stop;
    internal bool Running => _stop is not null;
    internal SetupPreparationStatus? Status
    {
        get; private set;
    }
    internal event Action? Changed;

    internal async Task StartAsync(InitialSetup setup)
    {
        if (Running)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _stop = stop;
        Status = new();
        Changed?.Invoke();
        var progress = new Progress<SetupPreparationStatus>(status =>
        {
            if (_stop == stop)
            {
                Status = status;
                Changed?.Invoke();
            }
        });
        try
        {
            await run(setup, progress, stop.Token);
        }
        catch (Exception exception) when (stop.IsCancellationRequested)
        {
            Status = Status with
            {
                Phase = "replay.cancelled"
            };
            if (exception is not OperationCanceledException)
            {
                AppLogger.Warning("Stopping initial preparation", exception.Message, exception);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Running initial preparation", exception.Message, exception);
            Status = Status with
            {
                Phase = "setup.work_error"
            };
        }
        finally
        {
            _stop = null;
            Changed?.Invoke();
        }
    }

    internal void Stop() => _stop?.Cancel();

    internal void ClearResult()
    {
        if (!Running)
        {
            Status = null;
        }
    }
}

internal static class SetupPreparation
{
    internal static (bool Maps, bool Plays) Operations(InitialSetup setup, OsuDataLocations locations) =>
        (locations.Available && setup.PrepareMaps,
            locations.Available && setup.AnalyzePlays && !string.IsNullOrWhiteSpace(setup.Player));

    internal static bool CanStart(InitialSetup setup, OsuDataLocations locations) =>
        Operations(setup, locations) is (true, _) or (_, true);

    internal static async Task RunAsync(InitialSetup setup,
        Func<LazerPlayMsdInput, CancellationToken, Task<LazerPlayMsdResult?>> calculate,
        IProgress<SetupPreparationStatus> progress, CancellationToken token)
    {
        var status = new SetupPreparationStatus();
        var locations = OsuDataLocations.Resolve(setup.Folders);
        var operations = Operations(setup, locations);

        void Report(SetupPreparationStatus next)
        {
            status = next;
            progress.Report(status);
        }

        if (operations.Maps)
        {
            Report(status with
            {
                Phase = "setup.maps_phase"
            });
            try
            {
                await PracticeSearch.RunAsync(LocalLibrary.OsuMania, calculate,
                    new InlineProgress<PracticeSearchResult>(result => Report(status with { Maps = result with { Batch = [] } })),
                    token, farm: false, locations: locations, prepareFarm: true).ConfigureAwait(false);
                if (status.Maps?.Total is null or 0)
                {
                    Report(status with
                    {
                        MapIssue = "setup.no_maps"
                    });
                }
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                AppLogger.Warning("Preparing the local map catalog", exception.Message, exception);
                Report(status with
                {
                    MapIssue = "progress.scan_error"
                });
            }
        }
        else if (setup.PrepareMaps)
        {
            Report(status with
            {
                MapIssue = "setup.no_locations"
            });
        }

        token.ThrowIfCancellationRequested();
        if (setup.AnalyzePlays)
        {
            if (!operations.Plays)
            {
                Report(status with
                {
                    PlayIssue = locations.Available ? "setup.no_owner" : "setup.no_locations"
                });
            }
            else
            {
                Report(status with
                {
                    Phase = "setup.plays_phase"
                });
                try
                {
                    using var import = new LocalReplayImport(LocalLibrary.OsuMania, token, locations);
                    var history = new PlayMsdHistory(AppPaths.PlayMsdDirectory);
                    var clock = Stopwatch.StartNew();
                    var result = await import.RunAsync(setup.Player!, history, calculate,
                        new InlineProgress<ReplayImportProgress>(part =>
                        {
                            if (status.Plays is null || part.Done >= part.Total || clock.ElapsedMilliseconds >= 150)
                            {
                                Report(status with
                                {
                                    Plays = part
                                });
                                clock.Restart();
                            }
                        }), token).ConfigureAwait(false);
                    Report(status with
                    {
                        Plays = result,
                        PlayIssue = result.Total == 0 ? "replay.empty" : null
                    });
                }
                catch (Exception exception) when (!token.IsCancellationRequested)
                {
                    AppLogger.Warning("Preparing local play history", exception.Message, exception);
                    Report(status with
                    {
                        PlayIssue = "replay.error"
                    });
                }
            }
        }
        token.ThrowIfCancellationRequested();
        Report(status with
        {
            Phase = "setup.work_done"
        });
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private async void OsuApi_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanConfigureTrackerKey || _manualRestartInProgress || _recoveringWidget || _isClosing)
        {
            return;
        }

        _manualRestartInProgress = true;
        try
        {
            if (await new OsuApiDialog().ShowDialog<bool>(this) && !_isClosing)
            {
                _widgetRecoveryTimer.Stop();
                _widgetRecovery.Reset();
                await StartTrackerModeAsync();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error(L("tracker.osu_api_failed"), exception);
        }
        finally
        {
            _manualRestartInProgress = false;
            if (CanRecoverWidget() && _widgetRecovery.IsPending)
            {
                _widgetRecoveryTimer.Start();
            }
        }
    }

    private Task<LazerPlayMsdResult?> CalculateLazerMsdAsync(LazerPlayMsdInput input, CancellationToken cancellationToken) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            timeout.Token.ThrowIfCancellationRequested();
            var browser = CreateHeadlessBrowser();
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
            {
                if (e.IsSuccess)
                {
                    ready.TrySetResult();
                }
            }

            browser.NavigationCompleted += NavigationCompleted;
            try
            {
                browser.NavigateToString("<!doctype html><html><body></body></html>", new Uri("https://lazer-rating.invalid/"));
                await ready.Task.WaitAsync(timeout.Token);
                return await LazerPlayMsdCalculator.CalculateAsync(browser, input, timeout.Token);
            }
            finally
            {
                browser.NavigationCompleted -= NavigationCompleted;
                browser.NavigationCompleted -= HeadlessBrowser_NavigationCompleted;
                if (ReferenceEquals(HeadlessBrowserHost.Child, browser))
                {
                    HeadlessBrowserHost.Child = null;
                }
            }
        });

    private async Task VerifyLazerRatingAsync()
    {
        const string header = "osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Fixture\nArtist:Fixture\nCreator:Fixture\nVersion:Rating\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n[TimingPoints]\n0,500,4,2,1,100,1,0\n[HitObjects]\n";
        var rows = Enumerable.Range(0, 256).Select(i => FormattableString.Invariant($"{64 + i % 4 * 128},192,{1000 + i * 100},1,0,0:0:0:0:"));
        var raw = header + string.Join('\n', rows);
        var msd = await CalculateLazerMsdAsync(new(raw, 0.98, [230, 20, 2, 2, 1, 1], [], 4, 0, 8, 1, null), CancellationToken.None);
        if (msd is not { Msd: > 0, UsedReplay: false })
        {
            throw new InvalidOperationException("MinaCalc returned no play rating for the verification chart.");
        }

        AppLogger.Info("Desktop startup check", FormattableString.Invariant($"Lazer MinaCalc produced {msd.Msd:F2} MSD."));
    }
}

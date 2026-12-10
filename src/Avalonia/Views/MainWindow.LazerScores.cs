using Avalonia.Controls;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private readonly HashSet<LazerCalculationPage> _lazerCalculationPages = [];
    private LazerCalculationPage? _liveLazerCalculationPage;
    private bool _lazerCalculatorsClosing;

    private Task<LazerPlayMsdResult?> CalculateLazerMsdAsync(LazerPlayMsdInput input, CancellationToken cancellationToken) =>
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = _liveLazerCalculationPage ??= CreateLazerCalculationPage(HeadlessBrowserHost);
            return page.CalculateAsync(input, cancellationToken);
        });

    private LazerCalculationPage CreateLazerCalculationPage(Border host)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_lazerCalculatorsClosing)
        {
            throw new OperationCanceledException(new CancellationToken(canceled: true));
        }

        var page = new LazerCalculationPage(host, () => CreateHeadlessBrowser(host),
            disposed => _lazerCalculationPages.Remove(disposed), logLivePlays: ReferenceEquals(host, HeadlessBrowserHost));
        _lazerCalculationPages.Add(page);
        return page;
    }

    private Task StopLazerCalculatorAsync()
    {
        Dispatcher.UIThread.VerifyAccess();
        _lazerCalculatorsClosing = true;
        var pages = _lazerCalculationPages.ToArray();
        return Task.WhenAll(pages.Select(page => page.DisposeAsync().AsTask()));
    }

    private async Task VerifyLazerRatingAsync()
    {
        const string header = "osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Fixture\nArtist:Fixture\nCreator:Fixture\nVersion:Rating\n[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n[TimingPoints]\n0,500,4,2,1,100,1,0\n[HitObjects]\n";
        var rows = Enumerable.Range(0, 256).Select(i => FormattableString.Invariant($"{64 + i % 4 * 128},192,{1000 + i * 100},1,0,0:0:0:0:"));
        var raw = header + string.Join('\n', rows);
        var play = new LazerPlayMsdInput(raw, 0.98, [230, 20, 2, 2, 1, 1], [], 4, 0, 8, 1, null);
        var msd = await CalculateLazerMsdAsync(play, CancellationToken.None);
        if (msd is not { Msd: > 0, UsedReplay: false })
        {
            throw new InvalidOperationException("MinaCalc returned no play rating for the verification chart.");
        }

        var surface = HeadlessBrowserHost.Child;
        var chartTask = CalculateLazerMsdAsync(play with
        {
            ChartOnly = true,
            IncludeTimeline = true
        }, CancellationToken.None);
        var alternative = CalculateLazerMsdAsync(play with
        {
            Rate = 1.5
        }, CancellationToken.None);
        var chart = await chartTask;
        var higherRate = await alternative;
        if (chart?.Chart?.RiceTimeline is not { Points.Count: >= 2 })
        {
            throw new InvalidOperationException("The packaged calculator did not produce the chart timeline.");
        }
        if (higherRate is not { Msd: > 0, UsedReplay: false } || higherRate.Msd == msd.Msd)
        {
            throw new InvalidOperationException("The queued calculation did not produce a distinct rating for the faster rate.");
        }

        using (var stop = new CancellationTokenSource())
        {
            var canceled = CalculateLazerMsdAsync(play, stop.Token);
            stop.Cancel();
            await VerifyCalculationCanceledAsync(canceled);
        }
        var practice = await CalculateLazerMsdAsync(new(raw, 0, [], [], 4, 0, 8, 1, null, PracticeOnly: true), CancellationToken.None);
        if (practice?.Practice is not { Msd: > 0, Skills.Length: 7, ScrollVelocity.Level: "none" })
        {
            throw new InvalidOperationException("The packaged practice chart did not produce the seven skills and SV rating.");
        }
        if (surface is null || !ReferenceEquals(surface, HeadlessBrowserHost.Child))
        {
            throw new InvalidOperationException("The calculator did not retain its native surface across requests.");
        }

        await using (var closingPage = CreateLazerCalculationPage(ReplayBrowserHost))
        {
            var closingJob = closingPage.CalculateAsync(play, CancellationToken.None);
            var disposal = closingPage.DisposeAsync();
            await VerifyCalculationCanceledAsync(closingJob);
            await disposal;
        }
        if (ReplayBrowserHost.Child is not null)
        {
            throw new InvalidOperationException("The disposed calculator left its native surface attached.");
        }

        LauncherTabs.SelectedItem = ProgressTab;
        if (!ProgressContent.IsVisible || WidgetContent.IsVisible)
        {
            throw new InvalidOperationException("My progress did not open.");
        }

        LauncherTabs.SelectedItem = WidgetTab;
        if (ProgressContent.IsVisible || !WidgetContent.IsVisible)
        {
            throw new InvalidOperationException("The widget tab did not reopen.");
        }

        AppLogger.Info("Desktop startup check", FormattableString.Invariant($"Lazer MinaCalc produced {msd.Msd:F2} MSD. Verified queued ratings, chart timeline, practice calculator, cancellation, surface reuse and disposal."));
    }

    private static async Task VerifyCalculationCanceledAsync(Task<LazerPlayMsdResult?> calculation)
    {
        try
        {
            await calculation;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException("The calculation completed after its request was canceled.");
    }
}

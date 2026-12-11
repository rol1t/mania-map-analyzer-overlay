using Avalonia.Controls;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

internal sealed class LazerCalculationPage(Border host, Func<NativeWebView> createBrowser,
    Action<LazerCalculationPage> release, bool logLivePlays) : IAsyncDisposable
{
    private static readonly TimeSpan _operationLimit = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private LazerCalculatorServer? _server;
    private NativeWebView? _browser;
    private Task? _disposeTask;
    private int _generation;
    private bool _closing;

    public Task<LazerPlayMsdResult?> CalculateAsync(LazerPlayMsdInput input, CancellationToken token) =>
        Dispatcher.UIThread.InvokeAsync(() => CalculateOnUiAsync(input, token));

    private async Task<LazerPlayMsdResult?> CalculateOnUiAsync(LazerPlayMsdInput input, CancellationToken token)
    {
        if (_closing)
        {
            throw new OperationCanceledException(new CancellationToken(canceled: true));
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, _shutdown.Token);
        await _gate.WaitAsync(stop.Token);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(_operationLimit);
            var logPlay = logLivePlays && !input.ChartOnly && !input.PracticeOnly && !input.Farm;
            try
            {
                if (logPlay)
                {
                    AppLogger.Debug("Play MSD calculation", "Calculation started.");
                }
                var calculator = await EnsureCalculatorAsync(timeout.Token);
                var result = await calculator.CalculateAsync(input, timeout.Token);
                if (logPlay)
                {
                    AppLogger.Debug("Play MSD calculation", result is null ? "No rating returned." : "Calculation completed.");
                }
                return result;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                if (logPlay)
                {
                    AppLogger.Debug("Play MSD calculation", "Calculation canceled.");
                }
                throw;
            }
            catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
            {
                AppLogger.Warning("MinaCalc WebView", "The calculator timed out. It will be recreated on the next request.");
                await ResetAsync();
                // Report a per-request calculator failure, which callers skip instead of stopping their whole scan or session.
                throw new InvalidOperationException("The local MinaCalc calculation did not finish in 30 seconds.",
                    new TimeoutException("The local MinaCalc calculation timed out.", exception));
            }
            catch (Exception exception)
            {
                if (logPlay)
                {
                    AppLogger.Debug("Play MSD calculation", $"Calculation failed ({exception.GetType().Name}).");
                }
                throw;
            }
            finally
            {
                if (_server?.Calculator.IsFaulted == true)
                {
                    await ResetAsync();
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<LazerPlayMsdCalculator> EnsureCalculatorAsync(CancellationToken token)
    {
        if (_server is { Calculator.IsFaulted: false } existing)
        {
            return existing.Calculator;
        }
        await ResetAsync();

        try
        {
            var server = _server = new LazerCalculatorServer();
            await server.StartAsync(token);
            token.ThrowIfCancellationRequested();
            var browser = _browser = createBrowser();
            browser.NavigationCompleted += NavigationCompleted;
            browser.ProcessTerminated += ProcessTerminated;
            browser.AdapterDestroyed += AdapterDestroyed;
            _generation++;
            AppLogger.Debug("MinaCalc WebView", $"Starting calculator navigation for {host.Name}, generation {_generation}.");
            browser.Navigate(server.Page);
            return server.Calculator;
        }
        catch
        {
            await ResetAsync();
            throw;
        }
    }

    private void NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => NavigationCompleted(sender, e));
            return;
        }

        if (ReferenceEquals(_browser, sender) && _server is { } server &&
            e.Request is { IsAbsoluteUri: true } request &&
            request.GetLeftPart(UriPartial.Path) == server.Page.GetLeftPart(UriPartial.Path))
        {
            AppLogger.Debug("MinaCalc WebView", $"Finished calculator navigation for {host.Name}, generation {_generation}, success={e.IsSuccess}.");
            if (!e.IsSuccess)
            {
                server.Calculator.Abort("Could not load the local MinaCalc calculator page.");
            }
        }
    }

    private void ProcessTerminated(object? sender, WebViewProcessTerminatedEventArgs e) =>
        InvalidateDocument(sender, "The MinaCalc WebView content process terminated.");

    private void AdapterDestroyed(object? sender, WebViewAdapterEventArgs e) =>
        InvalidateDocument(sender, "The MinaCalc WebView adapter was destroyed.");

    private void InvalidateDocument(object? sender, string reason)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => InvalidateDocument(sender, reason));
            return;
        }

        if (ReferenceEquals(_browser, sender) && _server is { } server && !server.Calculator.IsFaulted)
        {
            AppLogger.Warning("MinaCalc WebView", $"Calculator {host.Name}, generation {_generation}. {reason}");
            server.Calculator.Abort(reason);
        }
    }

    public ValueTask DisposeAsync() => new(Dispatcher.UIThread.InvokeAsync(() => _disposeTask ??= DisposeOnUiAsync()));

    private async Task DisposeOnUiAsync()
    {
        _closing = true;
        await _shutdown.CancelAsync();
        await _gate.WaitAsync();
        try
        {
            await ResetAsync();
        }
        finally
        {
            _gate.Release();
            _shutdown.Dispose();
            release(this);
        }
    }

    private async Task ResetAsync()
    {
        var browser = _browser;
        var server = _server;
        _browser = null;
        _server = null;
        try
        {
            if (browser is not null)
            {
                browser.NavigationCompleted -= NavigationCompleted;
                browser.ProcessTerminated -= ProcessTerminated;
                browser.AdapterDestroyed -= AdapterDestroyed;
                if (OperatingSystem.IsWindows() && ReferenceEquals(host.Child, browser))
                {
                    await FinishWindowsAttachmentAsync(browser);
                }
                if (ReferenceEquals(host.Child, browser))
                {
                    // The worker is isolated from native script callbacks. The
                    // active job has already ended or been invalidated here.
                    host.Child = null;
                }
                if (browser is WidgetWebView widget)
                {
                    widget.Retire();
                }
                AppLogger.Debug("MinaCalc WebView", $"Detached calculator for {host.Name}, generation {_generation}.");
            }
        }
        finally
        {
            if (server is not null)
            {
                await server.DisposeAsync();
            }
        }
    }

    private static async Task FinishWindowsAttachmentAsync(NativeWebView browser)
    {
        // Offscreen WebView2 posts a resize while the controller is attaching.
        // Let that work run while the controller is still valid.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            if (browser.TryGetPlatformHandle() is null)
            {
                var attached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void AdapterCreated(object? sender, WebViewAdapterEventArgs args) => attached.TrySetResult();

                browser.AdapterCreated += AdapterCreated;
                try
                {
                    if (browser.TryGetPlatformHandle() is null)
                    {
                        await attached.Task.WaitAsync(deadline.Token);
                    }
                }
                finally
                {
                    browser.AdapterCreated -= AdapterCreated;
                }
            }
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background, deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            AppLogger.Warning("Closing MinaCalc WebView", "The WebView2 controller did not finish attaching before shutdown.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLogger.Warning("Closing MinaCalc WebView", $"WebView2 attachment failed ({exception.GetType().Name}).");
        }
    }
}

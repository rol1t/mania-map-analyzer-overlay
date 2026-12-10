using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private WidgetWebView? _macLauncherBrowser;
    private WidgetWebView? _macFloatingBrowser;
    private WidgetWebView? _failedWidgetBrowser;
    private bool _webViewsDrained;

    private bool IsCurrentDocument(WidgetWebView browser, WidgetDocument document, int adapterGeneration) =>
        !_isClosing && ReferenceEquals(Browser, browser) && ReferenceEquals(_widgetDocument, document) &&
        browser.AdapterGeneration == adapterGeneration && !ReferenceEquals(browser, _failedWidgetBrowser);

    private void SwitchMacPresentationBrowser(WidgetWebView browser)
    {
        InvalidateBrowserNavigation();
        BeginNativePresentationSession();
        Browser = browser;
    }

    private void RetireBrowser(WidgetWebView browser)
    {
        Dispatcher.UIThread.VerifyAccess();
        browser.NavigationStarted -= Browser_NavigationStarted;
        browser.NavigationCompleted -= Browser_NavigationCompleted;
        browser.AdapterDestroyed -= Browser_AdapterDestroyed;
        browser.ProcessTerminated -= Browser_ProcessTerminated;
        browser.WebMessageReceived -= Browser_WebMessageReceived;
        browser.NewWindowRequested -= Browser_NewWindowRequested;
        if (browser.Parent is Border host && ReferenceEquals(host.Child, browser))
        {
            host.Child = null;
        }

        browser.Retire();
        if (ReferenceEquals(_failedWidgetBrowser, browser))
        {
            _failedWidgetBrowser = null;
        }
    }

    private void Browser_ProcessTerminated(object? sender, WebViewProcessTerminatedEventArgs e)
    {
        if (_isClosing || sender is not WidgetWebView browser)
        {
            return;
        }

        AppLogger.Warning("WebView process exited", $"View {browser.InstanceId}, adapter {browser.AdapterGeneration}, reason={e.Reason ?? "unknown"}.");
        if (!ReferenceEquals(browser, Browser))
        {
            Dispatcher.UIThread.Post(() => RetireInactiveMacBrowser(browser));
            return;
        }

        QueueTerminatedBrowserRecovery(browser);
    }

    private void QueueTerminatedBrowserRecovery(WidgetWebView browser)
    {
        _failedWidgetBrowser = browser;
        InvalidateBrowserNavigation();
        ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.process_exited"));
    }

    private void RetireInactiveMacBrowser(WidgetWebView browser)
    {
        if (_isClosing)
        {
            return;
        }

        if (ReferenceEquals(browser, Browser))
        {
            QueueTerminatedBrowserRecovery(browser);
            return;
        }

        if (ReferenceEquals(browser, _macFloatingBrowser))
        {
            RetireBrowser(browser);
            _macFloatingBrowser = null;
        }
        else if (ReferenceEquals(browser, _macLauncherBrowser))
        {
            _launcherPreview?.Dispose();
            RetireBrowser(browser);
            _macLauncherBrowser = CreateBrowser(BrowserHost.Background ?? Brushes.Black, offscreen: false);
            _launcherPreview = new LauncherSkinPreview(BrowserHost, WidgetContent.IsVisible, RefreshWidgetPngButton, _macLauncherBrowser);
            _ = ApplyPresentationAsync();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _webViewsDrained || !OperatingSystem.IsMacOS())
        {
            return;
        }

        e.Cancel = true;
        if (!_isClosing)
        {
            // Finish the original Closing callback before requesting Close again.
            _isClosing = true;
            Dispatcher.UIThread.Post(async () =>
            {
                if (!_windowClosed)
                {
                    await PrepareWebViewShutdownAsync();
                    if (!_windowClosed)
                    {
                        Close();
                    }
                }
            });
        }
    }

    internal async Task PrepareWebViewShutdownAsync()
    {
        _isClosing = true;
        InvalidateBrowserNavigation();
        BeginNativePresentationSession();
        _launcherPreview?.SetVisible(false);
        _homeSkinPreview?.SetVisible(false);
        try
        {
            var browsers = new[] { Browser, _macLauncherBrowser, _macFloatingBrowser,
                _launcherPreview?.Browser, _homeSkinPreview?.Browser }.OfType<WidgetWebView>().Distinct();
            await Task.WhenAll(browsers.Select(browser => browser.DrainScriptsAsync(_overlayFrameTimeout))
                .Append(StopLazerCalculatorAsync()));
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Closing WebView surfaces", exception.GetType().Name);
        }
        finally
        {
            _webViewsDrained = true;
        }
    }
}

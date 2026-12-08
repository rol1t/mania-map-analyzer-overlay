using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private readonly WidgetRecoveryQueue _widgetRecovery = new();
    private readonly DispatcherTimer _widgetRecoveryTimer = new() { Interval = WidgetRecoveryQueue.Delay };
    private string? _lastWidgetError;
    private bool _analysisNavigationRequested;
    private bool _recoveringWidget;
    private bool _manualRestartInProgress;
    private bool _copyingWidgetPng;

    private void ReportWidgetFailure(string operation, string message, bool restartAnalyzer = false, bool onlyWhileLoading = false)
    {
        var navigation = Volatile.Read(ref _browserNavigationGeneration);
        AppLogger.Error(operation, message, userVisible: false);
        if (Dispatcher.UIThread.CheckAccess())
        {
            QueueRecovery();
        }
        else
        {
            Dispatcher.UIThread.Post(QueueRecovery);
        }

        void QueueRecovery()
        {
            if (_isClosing || (!restartAnalyzer && navigation != Volatile.Read(ref _browserNavigationGeneration)) ||
                (onlyWhileLoading && _shadowPresentationReady))
            {
                return;
            }
            RememberWidgetError(operation, message);
            if (!CanRecoverWidget())
            {
                return;
            }

            if (_widgetRecovery.Enqueue(DateTimeOffset.UtcNow, restartAnalyzer, onlyWhileLoading))
            {
                _widgetRecoveryTimer.Interval = _widgetRecovery.RetryDelay;
                if (!_recoveringWidget && !_manualRestartInProgress)
                {
                    _widgetRecoveryTimer.Start();
                }
            }
        }
    }

    private bool CanRecoverWidget() => _initialized && !_isClosing && !_componentPreparationFailed && _analysisNavigationRequested;

    private void DiscardDocumentRecovery(bool onlyLoadingFailures = false)
    {
        _widgetRecovery.DiscardDocumentFailure(onlyLoadingFailures);
        if (!_widgetRecovery.IsPending)
        {
            _widgetRecoveryTimer.Stop();
        }
    }

    private async void WidgetRecoveryTimer_Tick(object? sender, EventArgs e)
    {
        _widgetRecoveryTimer.Stop();
        if (!CanRecoverWidget())
        {
            _widgetRecovery.Reset();
            return;
        }

        if (_recoveringWidget || _manualRestartInProgress || !_widgetRecovery.TryDequeue(DateTimeOffset.UtcNow, out var restartAnalyzer))
        {
            return;
        }

        _recoveringWidget = true;
        try
        {
            AppLogger.Info("Recovering widget", $"Recreating the presentation surface (restartAnalyzer={restartAnalyzer}).");
            ReplaceBrowser(_overlayMode ? Brushes.Transparent : BrowserHost.Background ?? Brushes.Black,
                offscreen: _overlayMode && !OperatingSystem.IsMacOS());
            Browser.IsHitTestVisible = !_overlayMode || !_windowsOverlay.IsClickThrough;
            BrowserHost.Child = Browser;
            NavigateCurrentAnalysis();

            if (restartAnalyzer && _headlessAnalysisController is { } controller)
            {
                await controller.StopAsync();
                if (_isClosing)
                {
                    return;
                }

                if (_headlessBrowser is not null)
                {
                    _headlessBrowser.NavigationCompleted -= HeadlessBrowser_NavigationCompleted;
                    HeadlessBrowserHost.Child = null;
                    _headlessBrowser = null;
                }

                await EnsureHeadlessBrowserReadyAsync();
                if (!_isClosing)
                {
                    await controller.StartAsync();
                }
            }
        }
        catch (Exception exception)
        {
            ReportWidgetFailure("Recovering widget", exception.ToString(), restartAnalyzer);
        }
        finally
        {
            _recoveringWidget = false;
            if (CanRecoverWidget() && _widgetRecovery.IsPending)
            {
                _widgetRecoveryTimer.Start();
            }
        }
    }

    private void RememberWidgetError(string operation, string message, Exception? exception = null)
    {
        if (_isClosing)
        {
            return;
        }

        var preview = operation + " — " + message;
        _lastWidgetError = exception is null ? preview : operation + Environment.NewLine + exception;
        var firstLine = preview.Split('\n', 2)[0].TrimEnd();
        ToolTip.SetTip(CopyErrorButton, firstLine.Length > 180 ? firstLine[..180] + "…" : firstLine);
        CopyErrorButton.Content = L("widget_error.copy");
        CopyErrorButton.IsVisible = true;
    }

    private async void CopyLastError_Click(object? sender, RoutedEventArgs e)
    {
        if (_lastWidgetError is not { } report)
        {
            return;
        }

        try
        {
            if (Clipboard is not { } clipboard)
            {
                CopyErrorButton.Content = L("widget_error.copy_failed");
                return;
            }
            await clipboard.SetTextAsync(report);
            if (!_isClosing && report == _lastWidgetError)
            {
                CopyErrorButton.Content = L("widget_error.copied");
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error("Copying widget error", exception, userVisible: false);
            CopyErrorButton.Content = L("widget_error.copy_failed");
        }
    }

    private void RefreshWidgetPngButton()
    {
        CopyPngButton.IsVisible = OperatingSystem.IsWindows();
        CopyPngButton.IsEnabled = OperatingSystem.IsWindows() && !_copyingWidgetPng && !_overlayMode &&
            _shadowPresentationReady && (!_useManiaTracker || !string.IsNullOrWhiteSpace(DisplayedBeatmapId)) &&
            Clipboard is not null && WindowsWidgetPngCapture.IsAvailable(Browser);
    }

    private string? DisplayedBeatmapId =>
        _useManiaTracker ? _trackerFrame?.View.BeatmapId : _runtimeCoordinator.CurrentViewState.BeatmapId;

    private async void CopyWidgetPng_Click(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || !CopyPngButton.IsEnabled || Clipboard is not { } clipboard)
        {
            return;
        }

        _copyingWidgetPng = true;
        RefreshWidgetPngButton();
        try
        {
            var browser = Browser;
            var generation = Volatile.Read(ref _browserNavigationGeneration);
            var beatmapId = DisplayedBeatmapId;
            var png = await WindowsWidgetPngCapture.CaptureAsync(browser);
            if (_isClosing || !ReferenceEquals(browser, Browser) || generation != Volatile.Read(ref _browserNavigationGeneration) ||
                !string.Equals(beatmapId, DisplayedBeatmapId, StringComparison.Ordinal))
            {
                return;
            }

            await WidgetPngClipboard.CopyAsync(clipboard, png);
            _model?.SetStatus(L("widget_png.copied"));
        }
        catch (Exception exception)
        {
            AppLogger.Error(L("widget_png.failed"), exception);
        }
        finally
        {
            _copyingWidgetPng = false;
            if (!_isClosing)
            {
                RefreshWidgetPngButton();
            }
        }
    }
}

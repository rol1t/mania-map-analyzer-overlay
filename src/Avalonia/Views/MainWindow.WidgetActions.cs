using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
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
    private int _macRecoveryAttempts;
    private DateTimeOffset? _macSurfaceReadySince;

    private void ReportWidgetFailure(string operation, string message, bool restartAnalyzer = false, bool onlyWhileLoading = false)
    {
        var navigation = Volatile.Read(ref _browserNavigationGeneration);
        AppLogger.Warning("Widget recovery requested", operation);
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

            if (OperatingSystem.IsMacOS() && _macRecoveryAttempts >= 3)
            {
                RememberWidgetError(operation, L("widget_error.recovery_stopped"));
                _model?.SetStatus(L("widget_error.recovery_stopped"));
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

    private bool CanRecoverWidget() => _initialized && !_isClosing && _analysisNavigationRequested;

    private void DiscardDocumentRecovery(bool onlyLoadingFailures = false)
    {
        _widgetRecovery.DiscardDocumentFailure(onlyLoadingFailures);
        if (!_widgetRecovery.IsPending)
        {
            _widgetRecoveryTimer.Stop();
        }
    }

    private void WidgetRecoveryTimer_Tick(object? sender, EventArgs e)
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
            if (OperatingSystem.IsMacOS())
            {
                _macRecoveryAttempts++;
            }
            AppLogger.Info("Recovering widget", $"Recreating view {Browser.InstanceId} (restartAnalyzer={restartAnalyzer}).");
            ReplaceBrowser(_overlayMode ? Brushes.Transparent : BrowserHost.Background ?? Brushes.Black,
                offscreen: _overlayMode && !OperatingSystem.IsMacOS());
            if (OperatingSystem.IsMacOS())
            {
                if (_overlayMode)
                {
                    _macFloatingBrowser = Browser;
                }
                else
                {
                    _macLauncherBrowser = Browser;
                }
            }
            Browser.IsHitTestVisible = !_overlayMode || !_windowsOverlay.IsClickThrough;
            ActiveBrowserHost.Child = Browser;
            NavigateCurrentAnalysis();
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
        CopyPngButton.IsEnabled = OperatingSystem.IsWindows() && !_copyingWidgetPng &&
            (_launcherPreview?.IsReady ?? _shadowPresentationReady) && !string.IsNullOrWhiteSpace(DisplayedBeatmapId) &&
            Clipboard is not null && WindowsWidgetPngCapture.IsAvailable(_launcherPreview?.Browser ?? Browser);
    }

    private string? DisplayedBeatmapId =>
        _localFrame?.View.BeatmapId;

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
            var browser = _launcherPreview?.Browser ?? Browser;
            var generation = Volatile.Read(ref _browserNavigationGeneration);
            var beatmapId = DisplayedBeatmapId;
            var png = await WindowsWidgetPngCapture.CaptureAsync(browser);
            if (_isClosing || !ReferenceEquals(browser, _launcherPreview?.Browser ?? Browser) || generation != Volatile.Read(ref _browserNavigationGeneration) ||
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

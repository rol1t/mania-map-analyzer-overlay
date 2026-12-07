using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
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
    private WidgetErrorWindow? _widgetError;
    private bool _analysisNavigationRequested;
    private bool _recoveringWidget;
    private bool _manualRestartInProgress;
    private bool _copyingWidgetPng;

    private void ReportWidgetFailure(string operation, string message, bool restartAnalyzer = false)
    {
        AppLogger.Error(operation, message, userVisible: false);
        Dispatcher.UIThread.Post(() =>
        {
            if (!CanRecoverWidget())
            {
                return;
            }

            if (_widgetRecovery.Enqueue(DateTimeOffset.UtcNow, restartAnalyzer) && !_recoveringWidget && !_manualRestartInProgress)
            {
                _widgetRecoveryTimer.Start();
            }

            ShowErrorPopup(operation, message);
        });
    }

    private bool CanRecoverWidget() => _initialized && !_isClosing && !_componentPreparationFailed && _analysisNavigationRequested;

    private async void WidgetRecoveryTimer_Tick(object? sender, EventArgs e)
    {
        _widgetRecoveryTimer.Stop();
        if (!CanRecoverWidget())
        {
            _widgetRecovery.Reset();
            return;
        }

        if (_recoveringWidget || _manualRestartInProgress || !_widgetRecovery.TryDequeue(out var restartAnalyzer))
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

    private void ShowErrorPopup(string operation, string message, Exception? exception = null)
    {
        if (_isClosing || !IsVisible)
        {
            return;
        }

        var preview = operation + " — " + message;
        var report = exception is null ? preview : operation + Environment.NewLine + exception;
        if (_widgetError is { } current)
        {
            current.UpdateError(preview, report);
            return;
        }

        var popup = new WidgetErrorWindow { Topmost = _overlayMode };
        popup.UpdateError(preview, report);
        var area = (Screens.ScreenFromPoint(Position) ?? Screens.Primary)?.WorkingArea;
        if (area is { } work)
        {
            var width = (int)Math.Ceiling(popup.Width * OverlayDesktopScaling);
            var right = Position.X + (int)Math.Round(ClientSize.Width * OverlayDesktopScaling);
            popup.Position = new PixelPoint(
                Math.Clamp(right - width - 16, work.X, Math.Max(work.X, work.Right - width - 8)),
                Math.Clamp(Position.Y + 48, work.Y, Math.Max(work.Y, work.Bottom - (int)(150 * OverlayDesktopScaling))));
        }

        popup.Closed += (_, _) => _widgetError = null;
        _widgetError = popup;
        try
        {
            popup.Show(this);
        }
        catch (Exception showException)
        {
            _widgetError = null;
            AppLogger.Error("Opening widget error notification", showException, userVisible: false);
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

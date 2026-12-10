using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private readonly MacOverlayWindowController? _macOverlay;
    private MacOverlayHotkeys? _macOverlayHotkeys;
    private NativeMenu? _previousDockMenu;
    private NativeMenuItem? _macOverlayInputMenu;
    private bool _macOverlayEditing;

    private double OverlayToolbarHeight => _macOverlay is null ? 0 : MacOverlayToolbar.Height;
    private double OverlayDesktopScaling => _macOverlay is null ? _floatingWindow.RenderScaling : _floatingWindow.DesktopScaling;

    [SupportedOSPlatform("macos")]
    private void EnterMacOverlay()
    {
        if (_macOverlay is null || global::Avalonia.Application.Current is not { } app)
        {
            throw new InvalidOperationException("The macOS overlay controls are unavailable.");
        }

        _macOverlay.Enter();
        _previousDockMenu = NativeDock.GetMenu(app);
        _macOverlayInputMenu = new NativeMenuItem();
        _macOverlayInputMenu.Click += (_, _) => ToggleMacOverlayInput();
        var exit = new NativeMenuItem(L("overlay.mac.back"));
        exit.Click += (_, _) => LeaveOverlayMode();
        NativeDock.SetMenu(app, new NativeMenu { Items = { _macOverlayInputMenu, exit } });
        _macOverlayHotkeys = new MacOverlayHotkeys(ToggleMacOverlayInput, LeaveOverlayMode);
        _macOverlayHotkeys.TryRegister();
        SetMacOverlayEditing(true);
    }

    [SupportedOSPlatform("macos")]
    private void ReleaseMacOverlay(bool windowIsOpen)
    {
        _macOverlayHotkeys?.Dispose();
        _macOverlayHotkeys = null;
        if (_macOverlayInputMenu is not null && global::Avalonia.Application.Current is { } app)
        {
            NativeDock.SetMenu(app, _previousDockMenu);
        }

        _macOverlayInputMenu = null;
        _previousDockMenu = null;
        _macOverlayEditing = false;
        MacOverlayToolbar.IsVisible = false;
        _macOverlay?.Leave(restoreWindow: windowIsOpen);
    }

    private void ToggleMacOverlayInput()
    {
        if (!OperatingSystem.IsMacOS() || !_overlayMode || _isClosing)
        {
            return;
        }

        try
        {
            SetMacOverlayEditing(!_macOverlayEditing);
            UpdateOverlayVisibility();
            if (_macOverlayEditing)
            {
                _floatingWindow.Activate();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error(L("overlay.mac.input_failed"), exception);
        }
    }

    [SupportedOSPlatform("macos")]
    private void SetMacOverlayEditing(bool enabled)
    {
        _macOverlay!.SetClickThrough(!enabled);
        _macOverlayEditing = enabled;
        MacOverlayToolbar.IsVisible = enabled;
        if (_macOverlayInputMenu is not null)
        {
            _macOverlayInputMenu.Header = L(enabled ? "overlay.mac.lock" : "overlay.mac.edit");
        }
    }

    private void MacOverlayDrag_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_macOverlayEditing && e.GetCurrentPoint(_floatingWindow).Properties.IsLeftButtonPressed)
        {
            _floatingWindow.BeginMoveDrag(e);
            e.Handled = true;
        }
    }

    private void MacOverlayLock_Click(object? sender, RoutedEventArgs e) => ToggleMacOverlayInput();

    private void MacOverlayExit_Click(object? sender, RoutedEventArgs e) => LeaveOverlayMode();

    [SupportedOSPlatform("macos")]
    private async Task VerifyMacOverlayAsync()
    {
        SetControlsEnabled(true);
        if (!OverlayButton.IsEnabled || _macOverlay is null)
        {
            throw new InvalidOperationException("The macOS overlay cannot be opened.");
        }

        WriteMemoryMarker("before");
        var launcher = Browser;
        var launcherAdapter = launcher.AdapterGeneration;
        WidgetWebView? floating = null;
        var floatingAdapter = 0;
        for (var iteration = 0; iteration < 50; iteration++)
        {
            await EnterOverlayModeAsync();
            if (iteration == 0)
            {
                await DesktopStartupCheck.VerifyTrackerCardAsync(Browser, NavigateCurrentAnalysis);
                floating = Browser;
                floatingAdapter = Browser.AdapterGeneration;
                _floatingWindow.Width += 24;
                ToggleMacOverlayInput();
                if (!_macOverlay.IsClickThrough || MacOverlayToolbar.IsVisible)
                {
                    throw new InvalidOperationException("The macOS overlay did not pass through mouse events.");
                }
                SetMacOverlayEditing(true);
            }

            if (!ReferenceEquals(floating, Browser) || Browser.AdapterGeneration != floatingAdapter ||
                !MacOverlayToolbar.IsVisible || !_macOverlay.IsVisible || _macOverlay.IsClickThrough)
            {
                throw new InvalidOperationException("The macOS overlay did not reuse its WebView adapter or open for editing.");
            }

            if (iteration % 10 == 9)
            {
                await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
            }

            LeaveOverlayMode();
            if (_overlayMode || _macOverlay.IsVisible || _macOverlay.IsClickThrough || !Toolbar.IsVisible ||
                !ReferenceEquals(Browser, launcher) || launcher.AdapterGeneration != launcherAdapter)
            {
                throw new InvalidOperationException("The macOS overlay did not restore the launcher window and its WebView adapter.");
            }
        }

        WriteMemoryMarker("after");
        await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
        await VerifyMacWidgetRecoveryAsync();
        NavigateCurrentAnalysis();

        static void WriteMemoryMarker(string stage)
        {
            var marker = $"WebView lifecycle memory: {stage}";
            Console.WriteLine(marker);
            Console.Out.Flush();
            AppLogger.Info("Desktop startup check", marker);
        }

        AppLogger.Info("Desktop startup check", "50 macOS overlay transitions retained both native WebView adapters.");
    }

    private async Task VerifyMacWidgetRecoveryAsync()
    {
        var previous = Browser;
        var fixture = DesktopStartupCheck.TrackerFixture;
        for (var version = 2; version < 12; version++)
        {
            SubmitLocalView(fixture with
            {
                View = fixture.View with
                {
                    Version = version,
                    BeatmapId = version.ToString()
                }
            });
            NavigateCurrentAnalysis();
        }

        SubmitLocalView(fixture);
        await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
        InvalidateBrowserNavigation();
        Browser.NavigateToString("<html><body>Missing widget document</body></html>");
        ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (ReferenceEquals(previous, Browser))
        {
            await Task.Delay(50, timeout.Token);
        }

        await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
    }
}

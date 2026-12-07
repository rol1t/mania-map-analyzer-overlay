using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    private double OverlayDesktopScaling => _macOverlay is null ? RenderScaling : DesktopScaling;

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
        if (windowIsOpen)
        {
            _macOverlay?.Leave();
        }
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
                Activate();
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
        if (_macOverlayEditing && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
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

        await EnterOverlayModeAsync();
        await DesktopStartupCheck.VerifyTrackerCardAsync(Browser, NavigateCurrentAnalysis);
        if (!MacOverlayToolbar.IsVisible || !_macOverlay.IsVisible || _macOverlay.IsClickThrough)
        {
            throw new InvalidOperationException("The macOS overlay did not open for editing.");
        }

        SetMacOverlayEditing(false);
        if (!_macOverlay.IsClickThrough || MacOverlayToolbar.IsVisible)
        {
            throw new InvalidOperationException("The macOS overlay did not pass through mouse events.");
        }

        LeaveOverlayMode();
        if (_overlayMode || _macOverlay.IsClickThrough || !Toolbar.IsVisible)
        {
            throw new InvalidOperationException("The macOS overlay did not restore the launcher window.");
        }

        AppLogger.Info("Desktop startup check", "macOS overlay, click-through, and launcher restoration verified.");
    }
}

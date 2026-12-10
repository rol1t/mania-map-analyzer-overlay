using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class WindowCaption : UserControl
{
    private Window? _window;

    public WindowCaption() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.PropertyChanged += WindowChanged;
            Refresh();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null)
        {
            _window.PropertyChanged -= WindowChanged;
            _window = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == Window.CanResizeProperty ||
            e.Property == Window.CanMinimizeProperty || e.Property == Window.CanMaximizeProperty)
        {
            Refresh();
        }
    }

    internal void Refresh()
    {
        if (_window is not { } window)
        {
            return;
        }
        var maximized = window.WindowState == WindowState.Maximized;
        CaptionActions.Margin = maximized ? default : new Thickness(0, 0, 6, 0);
        RestoreIcon.IsVisible = maximized;
        MaxIcon.IsVisible = !maximized;
        Maximize.IsVisible = window.CanResize && window.CanMaximize;
        Minimize.IsVisible = window.CanMinimize;
        NameButton(Minimize, "minimize");
        NameButton(Maximize, maximized ? "restore" : "maximize");
        NameButton(Dismiss, "close");
    }

    private static void NameButton(Button button, string key)
    {
        var label = UiText.Get("caption." + key);
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
    }

    private void Drag_Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (_window is not { } window || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        if (e.ClickCount == 2 && window.CanResize && window.CanMaximize)
        {
            ToggleMaximized(window);
        }
        else if (e.ClickCount == 1)
        {
            window.BeginMoveDrag(e);
        }
        e.Handled = true;
    }

    private static void ToggleMaximized(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Maximize_Click(object? sender, RoutedEventArgs e)
    {
        if (_window is { CanMaximize: true, CanResize: true } window)
        {
            ToggleMaximized(window);
        }
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e)
    {
        if (_window is { CanMinimize: true } window)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => _window?.Close();
}

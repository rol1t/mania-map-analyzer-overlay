using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class WidgetErrorWindow : Window
{
    private string _report = string.Empty;

    public WidgetErrorWindow()
    {
        InitializeComponent();
    }

    internal void UpdateError(string preview, string report)
    {
        _report = report;
        Title = Heading.Text = UiText.Get("dialog.error.title");
        Details.Text = preview;
        CopyHint.Text = UiText.Get("widget_error.copy");
        AutomationProperties.SetName(CopyButton, CopyHint.Text);
        AutomationProperties.SetName(CloseButton, UiText.Get("widget_error.close"));
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = Clipboard;
        if (clipboard is null)
        {
            CopyHint.Text = UiText.Get("widget_error.copy_failed");
            return;
        }

        try
        {
            var report = _report;
            await clipboard.SetTextAsync(report);
            if (string.Equals(report, _report, StringComparison.Ordinal))
            {
                CopyHint.Text = UiText.Get("widget_error.copied");
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error("Copying widget error", exception, userVisible: false);
            CopyHint.Text = UiText.Get("widget_error.copy_failed");
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}

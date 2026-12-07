using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class TrackerKeyDialog : Window
{
    private bool _saving;

    public TrackerKeyDialog()
    {
        InitializeComponent();
        Title = UiText.Get("tracker.key_title");
        var storageName = UiText.Get(OperatingSystem.IsWindows() ? "tracker.key_windows_store" : "tracker.key_mac_store");
        Instructions.Text = UiText.Format("tracker.key_instructions", storageName);
        GetKeyButton.Content = UiText.Get("tracker.key_get");
        AutomationProperties.SetName(KeyBox, UiText.Get("tracker.key_toolbar"));
        PasteButton.Content = UiText.Get("tracker.key_paste");
        CancelButton.Content = UiText.Get("tracker.key_cancel");
        SaveButton.Content = UiText.Get("tracker.key_save");
        Opened += (_, _) => KeyBox.Focus();
        Closing += (_, args) => args.Cancel = _saving;
    }

    private void GetKey_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(ManiaTrackerApiKey.DeveloperPage) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warning("Opening Mania Tracker key page", "Could not open the system browser.", exception);
            ShowError("tracker.key_browser_error");
        }
    }

    private async void Paste_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var text = Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            if (ManiaTrackerApiKey.Normalize(text) is { } key)
            {
                KeyBox.Text = key;
                KeyBox.Focus();
                ErrorText.IsVisible = false;
            }
            else
            {
                ShowError("tracker.key_invalid");
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Pasting Mania Tracker key", "Could not read the clipboard.", exception);
            ShowError("tracker.key_clipboard_error");
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_saving)
        {
            return;
        }

        if (ManiaTrackerApiKey.Normalize(KeyBox.Text) is not { } key)
        {
            ShowError("tracker.key_invalid");
            KeyBox.Focus();
            return;
        }

        _saving = true;
        ErrorText.IsVisible = false;
        Form.IsEnabled = false;
        try
        {
            await ManiaTrackerApiKey.SaveAsync(key);
        }
        catch (Exception exception) when (ManiaTrackerApiKey.IsStorageError(exception))
        {
            AppLogger.Warning("Saving the Mania Tracker key", "Could not access the system credential store.", exception);
            ShowError("tracker.key_storage_error");
            return;
        }
        finally
        {
            _saving = false;
            Form.IsEnabled = true;
        }

        KeyBox.Clear();
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);

    private void ShowError(string key)
    {
        ErrorText.Text = UiText.Get(key);
        ErrorText.IsVisible = true;
    }
}

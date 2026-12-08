using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.ViewModels;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private bool _useManiaTracker;
    private ManiaTrackerSession? _trackerSession;
    private ManiaTrackerFrame? _trackerFrame;
    private long _trackerSessionGeneration;

    private bool TrackerSourceRequested =>
        _model?.Settings.UseManiaTrackerForPlatform(OperatingSystem.IsMacOS()) == true;

    private bool CanConfigureTrackerKey => _useManiaTracker && ManiaTrackerApiKey.SupportsStorage;

    private bool CanLaunchLazer => _useManiaTracker && TrackerSourceRequested &&
        LazerLauncher.IsSupported && _trackerFrame?.Connected != true;

    private void ApplyTrackerSourceLabels()
    {
        var sourceIsFixed = OperatingSystem.IsMacOS();
        SourceSelector.IsVisible = !sourceIsFixed;
        FixedSourceLabel.IsVisible = sourceIsFixed;
        TrackerKeyButton.IsVisible = CanConfigureTrackerKey;
        TrackerKeyButton.Content = L("tracker.key_toolbar");
        OsuApiButton.IsVisible = CanConfigureTrackerKey;
        OsuApiButton.Content = L("tracker.osu_api");
        if (sourceIsFixed)
        {
            FixedSourceLabel.Text = L("tracker.source");
            return;
        }

        TosuSourceOption.Content = L("tracker.source_tosu");
        TrackerSourceOption.Content = L("tracker.source");
        SourceSelector.SelectedItem = TrackerSourceRequested ? TrackerSourceOption : TosuSourceOption;
    }

    private async void TrackerKey_Click(object? sender, RoutedEventArgs e)
    {
        if (!CanConfigureTrackerKey || _isClosing || _manualRestartInProgress || _recoveringWidget)
        {
            return;
        }

        _manualRestartInProgress = true;
        try
        {
            if (await new TrackerKeyDialog().ShowDialog<bool>(this) && !_isClosing)
            {
                _widgetRecoveryTimer.Stop();
                _widgetRecovery.Reset();
                await StartTrackerModeAsync();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error(L("tracker.key_setup_error"), exception);
        }
        finally
        {
            _manualRestartInProgress = false;
            if (CanRecoverWidget() && _widgetRecovery.IsPending)
            {
                _widgetRecoveryTimer.Start();
            }
        }
    }

    private void SourceSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (OperatingSystem.IsMacOS() || _isClosing || !SourceSelector.IsEnabled ||
            _model is not { } model || SourceSelector.SelectedItem is not ComboBoxItem selected)
        {
            return;
        }

        bool useTracker = ReferenceEquals(selected, TrackerSourceOption);
        if (model.Settings.UseManiaTracker == useTracker)
        {
            return;
        }

        SourceSelector.IsEnabled = false;
        // Let Avalonia finish committing the ComboBox selection before closing or restoring it.
        Dispatcher.UIThread.Post(() => RestartForSourceChange(model, useTracker));
    }

    private void RestartForSourceChange(MainViewModel model, bool useTracker)
    {
        if (_isClosing)
        {
            return;
        }

        var previous = model.Settings.UseManiaTracker;
        try
        {
            LauncherRestart.Prepare(() =>
            {
                model.Settings.UseManiaTracker = useTracker;
                model.SaveSettings();
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            model.Settings.UseManiaTracker = previous;
            ApplyTrackerSourceLabels();
            SourceSelector.IsEnabled = true;
            AppLogger.Error(L("tracker.source_change_failed"), exception);
            return;
        }

        Close();
    }

    private async Task LaunchLazerAsync(MainViewModel model)
    {
        var executable = LazerLauncher.FindExecutable(model.Settings.LazerExecutablePath);
        if (executable is null)
        {
            if (OperatingSystem.IsMacOS() && StorageProvider.CanPickFolder)
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = L("tracker.lazer_select_mac")
                });
                if (folders.Count == 0 || _isClosing || !CanLaunchLazer)
                {
                    return;
                }

                executable = folders[0].TryGetLocalPath() is { } folder ? MacLazerApplication.FindInDirectory(folder) : null;
                if (executable is null)
                {
                    await InfoAsync(L("tracker.launch_lazer"), L("tracker.lazer_not_found_mac"));
                    return;
                }
            }
            else if (OperatingSystem.IsWindows() && StorageProvider.CanOpen)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = L("tracker.lazer_select"),
                    FileTypeFilter = [new FilePickerFileType("osu!lazer") { Patterns = ["osu!.exe"] }]
                });
                if (files.Count == 0 || _isClosing || !CanLaunchLazer)
                {
                    return;
                }

                executable = files[0].TryGetLocalPath();
                if (executable is null || !LazerLauncher.IsWindowsLazer(executable))
                {
                    await InfoAsync(L("tracker.launch_lazer"), L("tracker.lazer_invalid"));
                    return;
                }
            }
            else
            {
                await InfoAsync(L("tracker.launch_lazer"), L("tracker.lazer_not_found"));
                return;
            }

            model.Settings.LazerExecutablePath = executable;
            try
            {
                model.SaveSettings();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warning("Saving the osu!lazer executable path", "Could not save launcher settings.", exception);
            }
        }

        if (LazerLauncher.RequiresUpdate(executable))
        {
            await InfoAsync(L("tracker.launch_lazer"), L("tracker.lazer_update"));
            return;
        }

        if (LazerLauncher.IsRunning(executable))
        {
            await InfoAsync(L("tracker.launch_lazer"), L("tracker.lazer_already_running"));
            return;
        }

        LazerLauncher.Start(executable);
        model.SetStatus(L("tracker.lazer_starting"), model.IsRunning);
    }

    private async Task StartTrackerModeAsync()
    {
        var generation = ++_trackerSessionGeneration;
        if (_trackerSession is { } previous)
        {
            _trackerSession = null;
            await previous.DisposeAsync();
        }

        if (_isClosing)
        {
            return;
        }

        _trackerFrame = null;
        SetComponentPreparationState(false);
        SetControlsEnabled(true);
        UpdateTrackerStatus(null);
        NavigateCurrentAnalysis();
        _presentationDelivery.SubmitDesktop(new OverlayViewState());
        _trackerSession = new ManiaTrackerSession(frame => Dispatcher.UIThread.Post(() =>
        {
            if (generation == _trackerSessionGeneration)
            {
                ReceiveTrackerFrame(frame);
            }
        }), CalculateLazerMsdAsync);
    }

    private void ReceiveTrackerFrame(ManiaTrackerFrame frame)
    {
        if (_isClosing || _trackerSession is null)
        {
            return;
        }

        _trackerFrame = frame;
        UpdateTrackerStatus(frame);
        SubmitTrackerView(frame);
        ApplyTrackerGameplay(frame);
        RefreshWidgetPngButton();
    }

    private void SubmitTrackerView(ManiaTrackerFrame frame)
    {
        _presentationDelivery.SubmitDesktop(frame.View with
        {
            Presentation = new OverlayPresentationViewState
            {
                OverlayMode = _overlayMode,
                OsuWindowMinimized = _overlayWindow.IsMinimized
            }
        });
    }

    private void ApplyTrackerGameplay(ManiaTrackerFrame frame)
    {
        if (_overlayMode)
        {
            SetOverlaySuppressedByPlay(frame.View.Gameplay.IsPlaying == true, null);
        }
    }

    private void UpdateTrackerStatus(ManiaTrackerFrame? frame)
    {
        StatusDot.Fill = frame?.Connected == true ? Brushes.MediumSeaGreen : Brushes.SandyBrown;
        _model?.SetActiveGameClient(frame?.Connected == true ? "lazer" : null);
        var status = frame?.StatusKey ?? "tracker.waiting_lazer";
        if (!LazerLauncher.IsSupported && status == "tracker.waiting_lazer")
        {
            status = "tracker.waiting_lazer_manual";
        }

        if (CanConfigureTrackerKey && status is ("tracker.key_missing" or "tracker.key_rejected"))
        {
            status += "_ui";
        }

        _model?.SetStatus(L(status), frame?.Connected == true);
        SetComponentPreparationState(_componentPreparationFailed);
    }

    private void NavigateCurrentAnalysis()
    {
        if (!_useManiaTracker)
        {
            Navigate(AnalysisUrl);
            return;
        }

        _analysisNavigationRequested = true;
        InvalidateBrowserNavigation();
        // Match the loopback skin server's scheme so WebKit can embed its frame.
        // The reserved host keeps the launcher document on a separate origin.
        Browser.NavigateToString(_presentation.ReadTrackerDocument(), new Uri("http://tracker-overlay.invalid/"));
    }

    private static async Task<bool> IsTrackerDocumentAsync(NativeWebView browser)
    {
        var value = await browser.InvokeScript("String(!!document.getElementById('tracker-host'))");
        return string.Equals(value?.Trim('"'), "true", StringComparison.Ordinal);
    }
}

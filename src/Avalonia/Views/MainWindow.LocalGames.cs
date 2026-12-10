using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.ViewModels;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private LocalGameSession? _localSession;
    private LocalGameFrame? _localFrame;
    private long _localSessionGeneration;

    private bool CanLaunchLazer => LazerLauncher.IsSupported && _localFrame?.Connected != true;

    private void UpdateReconnectButton() => RestartButton.Content = L(CanLaunchLazer ? "tracker.launch_lazer" : "tracker.reconnect");

    private void ApplyLocalGameLabels()
    {
        ReplayImportPanel.IsVisible = true;
        LauncherTabs.IsVisible = true;
        HomeTabLabel.Text = L("home.title");
        HomeSettingsButton.Content = L("home.customize");
        HomeScreen.Localize();
        WidgetTabLabel.Text = L("progress.widget");
        ProgressTabLabel.Text = L("progress.title");
        LazerSetupLabel.Text = L("tracker.connection_setup");
        StableReaderSettings.IsVisible = OperatingSystem.IsWindows();
        StableReaderStatus.Text = L("practice.stable_reader");
        LazerSetupButton.Content = L(OperatingSystem.IsLinux() ? "tracker.setup_flatpak" : "tracker.setup_normal_launch");
        LazerAppImageButton.IsVisible = OperatingSystem.IsLinux();
        LazerAppImageButton.Content = L("tracker.setup_appimage");
        ProgressView.Localize();
        ReplayImportButton.Content = L(_replayImportStop is null ? "replay.import" : "replay.cancel");
        ReplayPlayer.PlaceholderText = L("replay.player");
    }

    private async void LazerSetup_Click(object? sender, RoutedEventArgs e)
    {
        var appImage = sender == LazerAppImageButton;
        LazerSetupButton.IsEnabled = LazerAppImageButton.IsEnabled = false;
        try
        {
            if (appImage)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L("tracker.pick_linux_executable") });
                if (files.Count == 0 || _isClosing)
                {
                    return;
                }
                var path = files[0].TryGetLocalPath() ?? throw new IOException(L("tracker.pick_linux_executable"));
                await LazerLaunchSetup.CreateLinuxShortcutAsync(path);
            }
            else
            {
                await LazerLaunchSetup.EnableAsync();
            }

            await InfoAsync(L("tracker.connection_setup"), L(appImage ? "tracker.appimage_ready" : "tracker.normal_launch_ready"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AppLogger.Warning("Configuring osu!lazer launch", ex.Message, ex);
            await InfoAsync(L("tracker.connection_setup"), UiText.Format("tracker.launch_setup_failed", ex.Message));
        }
        finally
        {
            LazerSetupButton.IsEnabled = LazerAppImageButton.IsEnabled = true;
        }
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

    private async Task StartLocalSessionAsync()
    {
        var generation = ++_localSessionGeneration;
        if (_localSession is { } previous)
        {
            _localSession = null;
            await previous.DisposeAsync();
        }

        if (_isClosing || generation != _localSessionGeneration || _model is not { } model)
        {
            return;
        }

        _localFrame = null;
        HomeScreen.SetFrame(null);
        SetControlsEnabled(true);
        UpdateLocalStatus(null);
        NavigateCurrentAnalysis();
        _presentationDelivery.SubmitDesktop(new OverlayViewState());
        _launcherPreview?.Submit(new OverlayViewState());
        _homeSkinPreview?.Submit(new OverlayViewState());
        var setup = model.Settings.Setup;
        var setupOwner = string.IsNullOrWhiteSpace(setup?.Player) ? null : setup.Player;
        _localSession = new LocalGameSession(frame =>
        {
            var queued = _overlayTiming is null ? 0 : Stopwatch.GetTimestamp();
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _localSessionGeneration)
                {
                    _overlayTiming?.ObserveDispatch(queued);
                    ReceiveLocalFrame(frame);
                }
            });
        }, CalculateLazerMsdAsync, model.Settings.ReplayPlayerName,
            LocalLibrary.OsuMania, model.Settings.ReplayPlayerName, setup?.AutomaticHistory != false,
            setup?.AutomaticHistory == true ? setupOwner : null,
            setup is null || setup.AnalyzePlays && setupOwner is not null);
    }

    private void ReceiveLocalFrame(LocalGameFrame frame)
    {
        if (_isClosing || _localSession is null)
        {
            return;
        }

        _localFrame = frame;
        UpdateLocalStatus(frame);
        SubmitLocalView(frame);
        if (HomeScreen.IsVisible)
        {
            HomeScreen.SetFrame(frame);
        }
        if ((ProgressContent.IsVisible || HomeScreen.IsVisible) && _replayImportStop is null)
        {
            ProgressView.RefreshIfChanged();
        }

        ApplyLocalGameplay(frame);
        RefreshWidgetPngButton();
    }

    private void SubmitLocalView(LocalGameFrame frame)
    {
        _launcherPreview?.Submit(frame.View);
        _homeSkinPreview?.Submit(frame.View);
        _presentationDelivery.SubmitDesktop(frame.View with
        {
            Presentation = new OverlayPresentationViewState
            {
                OverlayMode = _overlayMode,
                OsuWindowMinimized = _overlayWindow.IsMinimized
            }
        });
    }

    private void ApplyLocalGameplay(LocalGameFrame frame)
    {
        if (_overlayMode)
        {
            SetOverlaySuppressedByPlay(frame.View.Gameplay.IsPlaying == true, null);
        }
    }

    private void UpdateLocalStatus(LocalGameFrame? frame)
    {
        StatusDot.Fill = frame?.Connected == true ? Brush.Parse("#A4C7AF") : Brush.Parse("#DDB584");
        var client = frame?.Connected == true ? frame.View.GameClient : null;
        _model?.SetActiveGameClient(client);
        ProgressView.SetActiveGameClient(client);
        var status = frame?.StatusKey ?? "tracker.waiting_lazer";
        _model?.SetStatus(L(status), frame?.Connected == true);
        UpdateReconnectButton();
    }

    private void NavigateCurrentAnalysis()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_isClosing || _failedWidgetBrowser == Browser)
        {
            return;
        }

        _analysisNavigationRequested = true;
        InvalidateBrowserNavigation();
        var document = new WidgetDocument(_browserNavigationGeneration);
        _widgetDocument = document;
        _ = CheckDocumentReadyAsync(_documentLifetime.Token);
        // Match the loopback skin server's scheme so WebKit can embed its frame.
        // The reserved host keeps the launcher document on a separate origin.
        Browser.NavigateToString(document.Stamp(_presentation.ReadTrackerDocument()), document.Address);
    }
}

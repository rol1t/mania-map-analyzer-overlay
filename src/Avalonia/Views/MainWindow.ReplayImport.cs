using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private CancellationTokenSource? _replayImportStop;

    private void LauncherTab_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, sender) || ProgressView is null || _isClosing)
        {
            return;
        }

        var progress = LauncherTabs.SelectedItem == ProgressTab;
        var widget = LauncherTabs.SelectedItem == WidgetTab;
        HomeScreen.IsVisible = LauncherTabs.SelectedItem == HomeTab;
        WidgetContent.IsVisible = widget;
        SettingsPanel.IsVisible = LauncherTabs.SelectedItem == SettingsTab;
        _launcherPreview?.SetVisible(widget);
        _homeSkinPreview?.SetVisible(HomeScreen.IsVisible && HomeScreen.WidgetAreaVisible && _model?.Settings.UpdateWidgetOnHome == true);
        ProgressContent.IsVisible = progress;
        if (_model is not null && !_overlayMode)
        {
            SetNativePresentationVisible(IsVisible && widget);
        }

        if (HomeScreen.IsVisible && _model is not null)
        {
            HomeScreen.SetFrame(_localFrame);
            HomeScreen.InspectVisibleAttempt();
            RefreshHome();
            ProgressView.RefreshIfChanged();
        }
        else
        {
            HomeScreen.CancelInspection();
        }
        if (progress && DesktopCheck is null)
        {
            ProgressView.EnsurePracticeLoaded();
            ProgressView.RefreshIfChanged();
        }
    }

    private void ConnectProgress()
    {
        if (_model is null)
        {
            return;
        }

        ProgressView.SearchPractice = SearchPracticeAsync;
        ProgressView.FarmTargetChanged += ChangeFarmTarget;
        ProgressView.PlayerChanged = player =>
        {
            if (_model is not { } model || model.Settings.ReplayPlayerName == player)
            {
                return;
            }

            model.Settings.ReplayPlayerName = player;
            model.SaveSettings();
            _localSession?.SelectHistoryPlayer(player);

            if (ReplayPlayer.Items.Contains(player))
            {
                ReplayPlayer.SelectedItem = player;
            }
        };
    }

    private async Task SearchPracticeAsync(bool prepare, bool farm, IProgress<PracticeSearchResult> progress, CancellationToken token)
    {
        var calculateMissing = prepare || farm && _model?.Settings.Setup is null && _model?.Settings.SetupDraft is null;
        await using var page = calculateMissing ? CreateLazerCalculationPage(PracticeBrowserHost) : null;
        var analyzed = false;
        Task<LazerPlayMsdResult?> Calculate(LazerPlayMsdInput input, CancellationToken ct)
        {
            analyzed = true;
            return page!.CalculateAsync(input, ct);
        }
        try
        {
            var folders = SetupFolders;
            await Task.Run(() => PracticeSearch.RunAsync(LocalLibrary.OsuMania, page is null ? null : Calculate, progress, token, farm,
                locations: OsuDataLocations.Resolve(folders)), token);
        }
        finally
        {
            if ((analyzed || prepare) && !_isClosing)
            {
                InvalidateHomeCatalog();
                RefreshHome();
            }
        }
    }

    private async void ReplayImport_Click(object? sender, RoutedEventArgs e)
    {
        if (_replayImportStop is { } active)
        {
            active.Cancel();
            return;
        }
        if (_isClosing)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _replayImportStop = stop;
        ReplayImportButton.Content = L("replay.cancel");
        ReplayImportStatus.IsVisible = true;
        ReplayImportStatus.Text = L("replay.scanning");
        ReplayPlayer.IsEnabled = false;
        try
        {
            var folders = SetupFolders;
            using var import = await Task.Run(() => new LocalReplayImport(LocalLibrary.OsuMania, stop.Token,
                OsuDataLocations.Resolve(folders)), stop.Token);
            var players = import.Players;
            var player = ReplayPlayer.SelectedItem as string ?? _model?.Settings.ReplayPlayerName;
            ReplayPlayer.IsVisible = players.Length > 1;
            if (players.Length == 0)
            {
                ReplayImportStatus.Text = L("replay.empty");
                return;
            }
            if (players.Length == 1)
            {
                player = players[0];
            }
            else
            {
                ReplayPlayer.ItemsSource = players;
                player = players.FirstOrDefault(name => string.Equals(name, player, StringComparison.OrdinalIgnoreCase));
                ReplayPlayer.SelectedItem = player;
                if (player is null)
                {
                    ReplayImportStatus.Text = L("replay.choose");
                    return;
                }
            }

            if (_model is { } model && model.Settings.ReplayPlayerName != player)
            {
                model.Settings.ReplayPlayerName = player;
                model.SaveSettings();
            }
            _localSession?.SelectHistoryPlayer(player);

            await using var page = CreateLazerCalculationPage(ReplayBrowserHost);
            var timer = Stopwatch.StartNew();
            var progress = new Progress<ReplayImportProgress>(status =>
            {
                if (_replayImportStop != stop || _isClosing || stop.IsCancellationRequested)
                {
                    return;
                }
                ReplayImportStatus.Text = UiText.Format("replay.progress", status.Done, status.Total, status.Processed, status.Cached);
                if (timer.ElapsedMilliseconds >= 500)
                {
                    _localSession?.RefreshHistory();
                    timer.Restart();
                }
            });
            var history = new PlayMsdHistory(AppPaths.PlayMsdDirectory);
            var result = await Task.Run(() => import.RunAsync(player, history, page.CalculateAsync, progress, stop.Token), stop.Token);
            ReplayImportStatus.Text = UiText.Format("replay.done", result.Processed, result.Cached, result.Skipped);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            ReplayImportStatus.Text = L("replay.cancelled");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Importing local game results", ex, userVisible: false);
            ReplayImportStatus.Text = L("replay.error");
        }
        finally
        {
            _replayImportStop = null;
            if (!_isClosing)
            {
                ReplayImportButton.Content = L("replay.import");
                ReplayPlayer.IsEnabled = true;
                _localSession?.RefreshHistory();
                if (ProgressContent.IsVisible || HomeScreen.IsVisible)
                {
                    await ProgressView.LoadAsync(_model?.Settings.ReplayPlayerName);
                }
            }
        }
    }
}

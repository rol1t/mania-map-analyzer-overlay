using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private CancellationTokenSource? _homeCatalogStop;
    private Task<HomeCatalog>? _homeCatalog;
    private HomePracticeContext? _homeContext;
    private int _homeGeneration;

    private void InitializeHome()
    {
        ConnectProgress();
        HomeScreen.ResetLibrary(LocalLibrary.OsuMania);
        HomeScreen.CustomizeRequested += CustomizeHome;
        HomeScreen.MapRequested += OpenHomeMap;
        HomeScreen.WidgetSkinRequested += UpdateWidgetOnHome;
        HomeScreen.DifficultyChartVisibilityChanged += UpdateHomeDifficultyChart;
        HomeScreen.ClearedFilterChanged += UpdateHomeClearedFilter;
        HomeScreen.CategoryRequested += category =>
        {
            ProgressView.OpenPractice(category);
            LauncherTabs.SelectedItem = ProgressTab;
        };
        ProgressView.HomeContextChanged += RefreshHome;

        HomeScreen.SetWidgetSkinEnabled(_model?.Settings.UpdateWidgetOnHome == true);
        HomeScreen.SetDifficultyChartVisible(_model?.Settings.ShowHomeDifficultyChart != false);

        ApplyHomeLayout();
    }

    private async void UpdateHomeDifficultyChart(bool visible)
    {
        if (_model is not { } model || _isClosing)
        {
            return;
        }

        model.Settings.ShowHomeDifficultyChart = visible;
        try
        {
            model.SaveSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving the Home difficulty chart setting", exception.Message, exception);
            await InfoAsync(L("home.title"), L("home.save_error"));
        }
    }

    private async void UpdateHomeClearedFilter(PracticeCategory category, bool excludeCleared)
    {
        if (_model is not { } model || _isClosing)
        {
            return;
        }

        if (category == PracticeCategory.Warmup)
        {
            model.Settings.ExcludeClearedWarmup = excludeCleared;
        }
        else if (category == PracticeCategory.FirstPass)
        {
            model.Settings.ExcludeClearedPass = excludeCleared;
        }
        else
        {
            return;
        }

        try
        {
            model.SaveSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving the Home cleared-map filter", exception.Message, exception);
            await InfoAsync(L("home.title"), L("home.save_error"));
        }

        RefreshHome();
    }

    private async void UpdateWidgetOnHome(bool enabled)
    {
        if (_model is not { } model || _isClosing)
        {
            return;
        }

        model.Settings.UpdateWidgetOnHome = enabled;
        try
        {
            model.SaveSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving the Home widget setting", exception.Message, exception);
            await InfoAsync(L("home.title"), L("home.save_error"));
        }

        if (enabled)
        {
            await ApplyPresentationAsync();
        }
        else
        {
            _homeSkinPreview?.Dispose();
            _homeSkinPreview = null;
        }
    }

    private void UpdateHomeSkinPreview(LauncherSettings settings)
    {
        if (!settings.UpdateWidgetOnHome)
        {
            _homeSkinPreview?.Dispose();
            _homeSkinPreview = null;
            return;
        }

        try
        {
            _homeSkinPreview ??= new LauncherSkinPreview(HomeScreen.SkinPreviewHost,
                HomeScreen.IsVisible && HomeScreen.WidgetAreaVisible, RefreshWidgetPngButton);
            _homeSkinPreview.Mount(_folderSkinPresentation, settings, _presentation.ReadTrackerDocument());
            _homeSkinPreview.Submit(_localFrame?.View ?? new());
            _homeSkinPreview.SetVisible(HomeScreen.IsVisible && HomeScreen.WidgetAreaVisible);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Updating the Home widget preview", exception.Message, exception);
            _homeSkinPreview?.Dispose();
            _homeSkinPreview = null;
        }
    }

    private void ApplyHomeLayout()
    {
        if (_model is not { } model)
        {
            return;
        }
        if (!Enum.IsDefined(model.Settings.HomePreset))
        {
            model.Settings.HomePreset = HomePreset.Balance;
        }
        model.Settings.HomeLayouts ??= [];
        var layout = model.Settings.CurrentHomeLayout();
        if (layout.Accent is null)
        {
            HomeScreen.Resources.Remove("GraphiteAccent");
        }
        else
        {
            HomeScreen.Resources["GraphiteAccent"] = LauncherAccent.Resolve(layout.Accent).Swatch;
        }
        HomeScreen.ApplyLayout(model.Settings.HomePreset, layout);
    }

    private void HomeSettings_Click(object? sender, RoutedEventArgs e) => CustomizeHome();
    private async void CustomizeHome()
    {
        if (_model is not { } model)
        {
            return;
        }
        var dialog = new HomeSettingsDialog(model.Settings, ApplyHomeLayout);
        await dialog.ShowDialog(this);
        try
        {
            model.SaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving home layout", ex.Message, ex);
            await InfoAsync(L("home.customize"), L("home.save_error"));
        }
    }

    private async void OpenHomeMap(int id)
    {
        if (!await ProgressView.OpenMapAsync(id) && !_isClosing)
        {
            await InfoAsync(L("home.title"), L("practice.open_failed"));
        }
    }

    private void InvalidateHomeCatalog()
    {
        _homeGeneration++;
        _homeCatalogStop?.Cancel();
        _homeCatalogStop?.Dispose();
        _homeCatalogStop = null;
        _homeCatalog = null;
        _homeContext = null;
    }

    private async void RefreshHome()
    {
        if (_model is null || !HomeScreen.IsVisible || _isClosing || DesktopCheck is not null)
        {
            return;
        }
        var context = ProgressView.HomeContext with
        {
            ExcludeClearedWarmup = _model.Settings.ExcludeClearedWarmup,
            ExcludeClearedPass = _model.Settings.ExcludeClearedPass
        };
        if (_homeContext == context)
        {
            return;
        }
        _homeContext = context;
        HomeScreen.SetContext(context);
        var generation = ++_homeGeneration;
        _homeCatalogStop ??= new();
        var token = _homeCatalogStop.Token;
        try
        {
            var folders = SetupFolders;
            _homeCatalog ??= Task.Run(() => HomeCatalog.ReadAsync(LocalLibrary.OsuMania, token, OsuDataLocations.Resolve(folders)), token);
            var catalog = await _homeCatalog;
            if (generation != _homeGeneration || token.IsCancellationRequested)
            {
                return;
            }
            var recommendations = await Task.Run(() => catalog.Recommend(context, LocalLibrary.OsuMania), token);
            if (generation == _homeGeneration && !token.IsCancellationRequested)
            {
                HomeScreen.ShowMaps(catalog, recommendations, "home.empty");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (generation == _homeGeneration && !_isClosing)
            {
                AppLogger.Warning("Loading home recommendations", ex.Message, ex);
                HomeScreen.ShowMaps(null, null, "home.catalog_error");
                _homeCatalog = null;
                _homeContext = null;
            }
        }
    }
}

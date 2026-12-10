using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private readonly CustomWidgetSkins _customWidgetSkins = new();
    private readonly FolderSkins _folderSkins = new();
    private readonly FolderSkinPresentation _folderSkinPresentation;
    private bool _updatingSkinSelector;
    private bool _customSkinDialogOpen;

    private void InitializeSkinSelector()
    {
        if (CustomWidgetSkins.IsEnabled)
        {
            foreach (var skin in _customWidgetSkins.List())
            {
                AddSkinOption(skin);
            }
        }
        else
        {
            SkinSelector.Items.Remove(CustomSkinOption);
        }

        try
        {
            ReloadFolderSkinOptions();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error(L("folder_skin.refresh_error"), exception);
        }
    }

    private void ReloadFolderSkinOptions()
    {
        _updatingSkinSelector = true;
        try
        {
            _folderSkins.PrepareDirectory();
            var skins = _folderSkins.List();
            var previous = SkinSelector.Items.OfType<ListBoxItem>()
                .Where(item => item.Tag is string id && id.StartsWith(FolderSkins.Prefix, StringComparison.Ordinal)).ToArray();
            foreach (var item in previous)
            {
                SkinSelector.Items.Remove(item);
            }
            foreach (var skin in skins)
            {
                var item = new ListBoxItem { Tag = skin.Id, Content = skin.Name };
                ToolTip.SetTip(item, skin.Name);
                SkinSelector.Items.Add(item);
            }
        }
        finally
        {
            _updatingSkinSelector = false;
            RestoreSkinSelection();
        }
    }

    private ListBoxItem AddSkinOption(CustomWidgetSkin skin)
    {
        var item = new ListBoxItem { Tag = skin.Id, Content = skin.Name };
        ToolTip.SetTip(item, skin.Name);
        int index = SkinSelector.Items.IndexOf(CustomSkinOption);
        for (int i = SkinSelector.Items.IndexOf(LazerGraphiteSkin) + 1; i < index; i++)
        {
            if (SkinSelector.Items[i] is ListBoxItem { Content: string name } &&
                StringComparer.CurrentCultureIgnoreCase.Compare(skin.Name, name) < 0)
            {
                index = i;
                break;
            }
        }

        SkinSelector.Items.Insert(index, item);
        return item;
    }

    private void RestoreSkinSelection()
    {
        if (_model is not { } model)
        {
            return;
        }

        var settings = model.Settings;
        var selected = SkinSelector.Items.OfType<ListBoxItem>().FirstOrDefault(item =>
            item.Tag is string id && id == settings.OverlayPresetId) ??
            SkinSelector.Items.OfType<ListBoxItem>().First(item => Equals(item.Tag, BuiltInSkinFolders.ResolveId(settings)));
        SetSkinSelection(selected);
    }

    private void SetSkinSelection(ListBoxItem item)
    {
        _updatingSkinSelector = true;
        try
        {
            SkinSelector.SelectedItem = item;
        }
        finally
        {
            _updatingSkinSelector = false;
        }
    }

    private async void SkinSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model is null || _updatingSkinSelector || _customSkinDialogOpen ||
            SkinSelector.SelectedItem is not ListBoxItem selected)
        {
            return;
        }

        if (selected == CustomSkinOption)
        {
            // This dialog restores the previous item. Wait until Avalonia has committed the selection.
            Dispatcher.UIThread.Post(async () => await HandleSkinSelectionAsync(selected), DispatcherPriority.Background);
            return;
        }

        await HandleSkinSelectionAsync(selected);
    }

    private async Task HandleSkinSelectionAsync(ListBoxItem selected)
    {
        if (_model is not { } model || _isClosing || _customSkinDialogOpen || SkinSelector.SelectedItem != selected)
        {
            return;
        }

        try
        {
            if (CustomWidgetSkins.IsEnabled && selected == CustomSkinOption)
            {
                await CreateCustomSkinAsync();
            }
            else if (selected.Tag is string id && id != model.Settings.OverlayPresetId)
            {
                await SelectSkinAsync(id);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error("Applying widget skin", exception, userVisible: false);
            if (!_isClosing && IsVisible)
            {
                await InfoAsync(L("custom_skin.title"), L("custom_skin.open_error"));
            }
        }
    }

    private async void OpenSkinFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var directory = sender == OpenBuiltInSkinsButton ? BuiltInSkinFolders.Root : _folderSkins.PrepareDirectory();
            using var explorer = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLogger.Error("Opening the skins folder", exception, userVisible: false);
            await InfoAsync(L("launcher.skin_files"), L("folder_skin.open_error"));
        }
    }

    private async void RefreshSkins_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            ReloadFolderSkinOptions();
            if (_analysisNavigationRequested)
            {
                await ApplyPresentationAsync();
            }
            LauncherTabs.SelectedItem = WidgetTab;
            SkinSelector.Focus();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Refreshing widget skins", exception, userVisible: false);
            await InfoAsync(L("launcher.skin_files"), L("folder_skin.refresh_error"));
        }
    }

    private async Task CreateCustomSkinAsync()
    {
        _customSkinDialogOpen = true;
        try
        {
            RestoreSkinSelection();
            var template = CustomWidgetTemplate.Load(_presetCatalog, UiText.IsEnglish);
            var preview = new CustomWidgetPreview(_presentation, _presetCatalog);
            var dialog = new CustomWidgetSkinDialog(_customWidgetSkins, template, preview, DeleteCustomSkinAsync);
            if (await dialog.ShowDialog<CustomWidgetSkin?>(this) is { } skin && !_isClosing)
            {
                SetSkinSelection(AddSkinOption(skin));
                await SelectSkinAsync(skin.Id);
            }
        }
        finally
        {
            _customSkinDialogOpen = false;
        }
    }

    private async Task DeleteCustomSkinAsync(CustomWidgetSkin skin)
    {
        _customWidgetSkins.Delete(skin.Id);
        var wasActive = _model?.Settings.OverlayPresetId == skin.Id;
        if (wasActive)
        {
            SetSkinSelection(DefaultSkin);
        }

        var item = SkinSelector.Items.OfType<ListBoxItem>().FirstOrDefault(option => option.Tag is string id && id == skin.Id);
        if (item is not null)
        {
            SkinSelector.Items.Remove(item);
        }

        if (wasActive)
        {
            await SelectSkinAsync(OverlayPresetCatalog.DefaultPresetId);
        }
    }

    private async Task SelectSkinAsync(string id)
    {
        if (_model is not { } model)
        {
            return;
        }

        model.Settings.OverlayPresetId = id;
        model.Settings.OverlayLayoutMode = BuiltInSkinFolders.ResolveId(model.Settings);
        model.SaveSettings();
        if (_overlayMode)
        {
            _overlayVisibilityPolicy = ResolveOverlayVisibilityPolicy();
            UpdateOverlayVisibility();
        }
        if (_analysisNavigationRequested)
        {
            await ApplyPresentationAsync();
        }
    }
}

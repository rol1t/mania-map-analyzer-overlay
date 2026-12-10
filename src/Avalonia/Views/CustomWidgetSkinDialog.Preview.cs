using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class CustomWidgetSkinDialog
{
    private void EditorTabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, EditorTabs) || PreviewTab is null)
        {
            return;
        }

        if (PreviewTab.IsSelected)
        {
            QueuePreview();
        }
        else
        {
            ReleasePreviewBrowser();
        }

        UpdateButtons();
    }

    private void PreviewSkinSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        QueuePreview();
    }

    private string ReadPreviewCss() => SelectedSavedSkin?.Css ?? CssBox.Text ?? string.Empty;

    private void QueuePreview()
    {
        if (!_previewQueued && PreviewTab.IsSelected && IsVisible)
        {
            _previewQueued = true;
            Dispatcher.UIThread.Post(RenderPreview, DispatcherPriority.Background);
        }
    }

    private async void RenderPreview()
    {
        _previewQueued = false;
        if (_previewBusy || !PreviewTab.IsSelected || !IsVisible)
        {
            return;
        }

        var css = ReadPreviewCss();
        if (_previewCss == css)
        {
            return;
        }

        var browser = _previewBrowser;
        _previewBusy = true;
        try
        {
            if (browser is null)
            {
                browser = new WidgetWebView
                {
                    Background = (IBrush)this.FindResource("GraphiteCanvas")!,
                    Focusable = false,
                    IsHitTestVisible = false
                };
                _previewBrowser = browser;
                browser.NavigationCompleted += PreviewBrowser_NavigationCompleted;
                PreviewHost.Child = browser;
                browser.NavigateToString(_preview.BuildDocument(), new Uri("https://widget-skin-preview.invalid/"));
                return;
            }

            await browser.InvokeScript(CustomWidgetPreview.ApplyStylesheetScript(css));
            if (ReferenceEquals(browser, _previewBrowser))
            {
                _previewCss = css;
                CompletePreviewRender();
            }
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(browser, _previewBrowser))
            {
                ReportPreviewFailure(exception);
            }
        }
    }

    private void PreviewBrowser_NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!ReferenceEquals(sender, _previewBrowser))
        {
            return;
        }

        if (e.IsSuccess)
        {
            CompletePreviewRender();
        }
        else
        {
            ReportPreviewFailure(new InvalidOperationException("The WebView could not navigate to the skin preview."));
        }
    }

    private void CompletePreviewRender()
    {
        _previewBusy = false;
        if (_previewCss != ReadPreviewCss())
        {
            QueuePreview();
        }
    }

    private void ReportPreviewFailure(Exception exception)
    {
        ReleasePreviewBrowser();
        _previewBusy = false;
        AppLogger.Warning("Rendering a custom skin preview", exception.Message, exception);
        ShowFeedback("custom_skin.preview_error");
    }

    private void ReleasePreviewBrowser()
    {
        if (_previewBrowser is not { } browser)
        {
            return;
        }

        browser.NavigationCompleted -= PreviewBrowser_NavigationCompleted;
        _previewBrowser = null;
        _previewBusy = false;
        _previewCss = null;
        PreviewHost.Child = null;
    }

    private async void DeleteSkin_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || PreviewSkinSelector.SelectedItem is not PreviewChoice { Skin: { } skin } choice)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var confirmation = new MessageDialog(UiText.Get("custom_skin.delete"),
                UiText.Format("custom_skin.delete_confirmation", skin.Name), UiText.Get("custom_skin.delete"),
                UiText.Get("tracker.key_cancel"));
            if (await confirmation.ShowDialog<bool>(this))
            {
                await _deleteSkin(skin);
                PreviewSkinSelector.SelectedIndex = 0;
                _previewChoices.Remove(choice);
                ShowFeedback("custom_skin.deleted", isError: false);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Deleting a custom widget skin", exception.Message, exception);
            ShowFeedback("custom_skin.delete_error");
        }
        finally
        {
            SetBusy(false);
        }
    }
}

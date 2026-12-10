using System.Collections.ObjectModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class CustomWidgetSkinDialog : Window
{
    private readonly CustomWidgetSkins _skins;
    private readonly CustomWidgetTemplate _template;
    private readonly CustomWidgetPreview _preview;
    private readonly Func<CustomWidgetSkin, Task> _deleteSkin;
    private readonly ObservableCollection<PreviewChoice> _previewChoices;
    private bool _busy;
    private bool _previewQueued;
    private bool _previewBusy;
    private string? _previewCss;
    private NativeWebView? _previewBrowser;

    internal CustomWidgetSkinDialog(CustomWidgetSkins skins, CustomWidgetTemplate template,
        CustomWidgetPreview preview, Func<CustomWidgetSkin, Task> deleteSkin)
    {
        _skins = skins;
        _template = template;
        _preview = preview;
        _deleteSkin = deleteSkin;
        _previewChoices = [new PreviewChoice(UiText.Get("custom_skin.preview_draft"))];
        foreach (var skin in skins.List())
        {
            _previewChoices.Add(new PreviewChoice(skin.Name, skin));
        }

        InitializeComponent();
        Title = UiText.Get("custom_skin.title");
        NameLabel.Text = UiText.Get("custom_skin.name");
        NameBox.MaxLength = CustomWidgetSkins.MaxNameLength;
        AutomationProperties.SetName(NameBox, NameLabel.Text);
        TemplateTab.Header = UiText.Get("custom_skin.template");
        DesignBriefLabel.Text = UiText.Get("custom_skin.brief_label");
        DesignBriefBox.PlaceholderText = UiText.Get("custom_skin.brief_hint");
        AutomationProperties.SetName(DesignBriefBox, DesignBriefLabel.Text);
        AutomationProperties.SetName(PromptBox, UiText.Get("custom_skin.template"));
        PromptBox.Text = template.BuildPrompt(DesignBriefBox.Text);
        CssTab.Header = "CSS";
        CssHelp.Text = UiText.Get("custom_skin.css_help");
        CssBox.MaxLength = CustomWidgetSkins.MaxCssLength;
        CssBox.Text = template.StarterCss;
        PreviewTab.Header = UiText.Get("custom_skin.preview");
        PreviewHelp.Text = UiText.Get("custom_skin.preview_help");
        PreviewSkinSelector.ItemsSource = _previewChoices;
        PreviewSkinSelector.SelectedIndex = 0;
        AutomationProperties.SetName(PreviewSkinSelector, UiText.Get("custom_skin.preview_source"));
        DeleteSkinButton.Content = UiText.Get("custom_skin.delete");
        CopyPromptButton.Content = UiText.Get("custom_skin.copy");
        LoadCssButton.Content = UiText.Get("custom_skin.load");
        LoadCssButton.IsEnabled = StorageProvider.CanOpen;
        CancelButton.Content = UiText.Get("tracker.key_cancel");
        CreateButton.Content = UiText.Get("custom_skin.create");
        Opened += (_, _) => NameBox.Focus();
        Closing += (_, args) => args.Cancel = _busy;
        Closed += (_, _) => ReleasePreviewBrowser();
    }

    private CustomWidgetSkin? SelectedSavedSkin => (PreviewSkinSelector.SelectedItem as PreviewChoice)?.Skin;

    private void Input_Changed(object? sender, TextChangedEventArgs e)
    {
        if (sender == CssBox)
        {
            PreviewSkinSelector.SelectedIndex = 0;
            QueuePreview();
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var showingSavedSkin = PreviewTab.IsSelected && SelectedSavedSkin is not null;
        CreateButton.IsEnabled = !showingSavedSkin && CustomWidgetSkins.IsValidName(NameBox.Text) &&
            CustomWidgetSkins.IsValidCss(CssBox.Text);
        DeleteSkinButton.IsEnabled = showingSavedSkin;
    }

    private void DesignBrief_Changed(object? sender, TextChangedEventArgs e)
    {
        if (sender is TextBox input && PromptBox is not null)
        {
            PromptBox.Text = _template.BuildPrompt(input.Text);
        }
    }

    private async void CopyPrompt_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard is not { } clipboard)
            {
                throw new InvalidOperationException("The system clipboard is unavailable.");
            }

            await clipboard.SetTextAsync(_template.BuildPrompt(DesignBriefBox.Text));
            ShowFeedback("custom_skin.copied", isError: false);
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Copying the custom widget prompt", exception.Message, exception);
            ShowFeedback("custom_skin.copy_error");
        }
    }

    private async void LoadCss_Click(object? sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiText.Get("custom_skin.load"),
                FileTypeFilter = [new FilePickerFileType("CSS") { Patterns = ["*.css"], MimeTypes = ["text/css"] }]
            });
            if (files.Count == 0)
            {
                return;
            }

            using var file = files[0];
            using var reader = new StreamReader(await file.OpenReadAsync());
            var buffer = new char[CustomWidgetSkins.MaxCssLength + 1];
            var count = await reader.ReadBlockAsync(buffer.AsMemory());
            var css = new string(buffer, 0, count);
            if (!CustomWidgetSkins.IsValidCss(css))
            {
                ShowFeedback("custom_skin.invalid_css");
                return;
            }

            CssBox.Text = css;
            PreviewSkinSelector.SelectedIndex = 0;
            PreviewTab.IsSelected = true;
            QueuePreview();
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Opening custom widget CSS", exception.Message, exception);
            ShowFeedback("custom_skin.load_error");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text;
        var css = CssBox.Text;
        if (_busy || !CreateButton.IsEnabled || !CustomWidgetSkins.IsValidName(name) || !CustomWidgetSkins.IsValidCss(css))
        {
            return;
        }

        SetBusy(true);
        CustomWidgetSkin skin;
        try
        {
            skin = await _skins.CreateAsync(name!, css!);
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Creating a custom widget skin", exception.Message, exception);
            ShowFeedback("custom_skin.save_error");
            return;
        }
        finally
        {
            SetBusy(false);
        }

        Close(skin);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Form.IsEnabled = !busy;
        if (busy)
        {
            Feedback.IsVisible = false;
        }
    }

    private void ShowFeedback(string key, bool isError = true)
    {
        Feedback.Text = UiText.Get(key);
        Feedback.Foreground = isError ? Brush.Parse("#E8A5AA") : Brush.Parse("#A4C7AF");
        Feedback.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private sealed record PreviewChoice(string Name, CustomWidgetSkin? Skin = null)
    {
        public override string ToString() => Name;
    }
}

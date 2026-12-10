using Avalonia.Controls;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

// While the interactive widget has its own window, render the same local skin and game
// snapshots in the launcher. Each WebView has independent visibility and readiness.
internal sealed class LauncherSkinPreview : IDisposable
{
    private readonly Border _host;
    private readonly LatestWinsSnapshotPublisher<OverlayViewState> _publisher;
    private readonly Action _readyChanged;
    private readonly bool _ownsBrowser;
    private string? _mount;
    private WidgetDocument? _document;
    private long _navigationGeneration;
    private bool _visible;
    internal WidgetWebView Browser
    {
        get;
    }
    internal bool IsReady
    {
        get; private set;
    }

    internal LauncherSkinPreview(Border host, bool visible, Action readyChanged, WidgetWebView? existingBrowser = null)
    {
        _host = host;
        _visible = visible;
        _readyChanged = readyChanged;
        _ownsBrowser = existingBrowser is null;
        Browser = existingBrowser ?? new WidgetWebView { Background = host.Background };
        if (_ownsBrowser)
        {
            Browser.NewWindowRequested += BlockPopup;
        }
        Browser.WebMessageReceived += OnMessage;
        _publisher = new(state => _document is { } document ? MainWindow.PublishToBrowserAsync(Browser, document, state) : Task.CompletedTask,
            ex => AppLogger.Warning("Updating launcher preview", ex.Message), TimeSpan.FromSeconds(5),
            action => Dispatcher.UIThread.Post(action));
        if (!ReferenceEquals(host.Child, Browser))
        {
            host.Child = Browser;
        }
    }

    internal void Mount(FolderSkinPresentation presentation, LauncherSettings settings, string document)
    {
        _mount = Guid.NewGuid().ToString("N");
        var navigation = new WidgetDocument(++_navigationGeneration);
        _document = navigation;
        IsReady = false;
        _publisher.BeginPresentationSession();
        _publisher.SetPresentationVisible(_visible);
        var scripts = presentation.BuildLauncherPreview(settings, _mount);
        // The shell and scripts are packaged resources. The skin itself runs in the sandboxed iframe.
        var script = (scripts.SetupScript + ";\n" + scripts.ObserverScript).Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
        Browser.NavigateToString(navigation.Stamp(document.Replace("</body>", "<script>" + script + "</script></body>", StringComparison.Ordinal)),
            navigation.Address);
        _readyChanged();
    }

    private void OnMessage(object? sender, WebMessageReceivedEventArgs e)
    {
        if (_mount is null || _document?.ReadMessage(e.Body) is not { } message)
        {
            return;
        }
        if (message == "overlay:skin-ready:" + _mount)
        {
            IsReady = true;
            _publisher.SetBrowserReady(true);
            _readyChanged();
        }
        else if (message == "overlay:skin-failed:" + _mount)
        {
            AppLogger.Warning("Loading launcher preview", UiText.Get("widget_error.navigation_failed"));
        }
    }

    private static void BlockPopup(object? sender, WebViewNewWindowRequestedEventArgs e) => e.Handled = true;

    internal void SetVisible(bool visible)
    {
        _visible = visible;
        _publisher.SetPresentationVisible(visible);
    }

    internal void Submit(OverlayViewState view) => _publisher.Submit(view);

    public void Dispose()
    {
        _mount = null;
        _document = null;
        _publisher.BeginPresentationSession();
        Browser.WebMessageReceived -= OnMessage;
        if (_ownsBrowser)
        {
            Browser.NewWindowRequested -= BlockPopup;
            if (ReferenceEquals(_host.Child, Browser))
            {
                _host.Child = null;
            }

            Browser.Retire();
        }
    }
}

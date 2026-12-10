using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.ViewModels;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using ManiaMapAnalyzerOverlay.RealtimeAnalysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow : Window
{
    private static readonly TimeSpan _overlayFrameTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _documentLoadTimeout = TimeSpan.FromSeconds(15);

    private readonly OverlayPresetCatalog _presetCatalog = new();
    private readonly OverlayPresentationService _presentation;
    private readonly OverlayTiming? _overlayTiming = OverlayTiming.Create();
    private readonly UpdateService _updates = new();
    private readonly WindowsOverlayController _windowsOverlay;
    private readonly SemaphoreSlim _presentationGate = new(1, 1);
    private readonly IOverlayWindow _overlayWindow;
    private readonly OverlayPresentationDeliveryController _presentationDelivery;
    private readonly OverlaySurfaceLivenessMonitor _overlaySurfaceLiveness;
    private readonly OffscreenWebViewFrameObserver _offscreenFrameObserver;
    private readonly DispatcherTimer _overlaySurfaceWatchdogTimer;
    private static readonly JsonSerializerOptions _overlaySnapshotJsonOptions = new(JsonSerializerDefaults.Web);
    private WidgetWebView Browser { get; set; } = null!;
    private long _browserNavigationGeneration;
    private WidgetDocument? _widgetDocument;
    private CancellationTokenSource _documentLifetime = new();
    private CancellationTokenSource? _presentationLifetime;
    private bool _analysisDocumentLoaded;
    private MainViewModel? _model;
    private bool _initialized;
    private bool _overlayMode;
    private bool _overlayWidgetSized;
    private bool _overlayPlayStateKnown;
    private bool _overlayIsPlaying;
    private bool? _overlayIsPaused;
    private bool _overlaySuppressedByPolicy;
    private string _overlayVisibilityPolicy = OverlayVisibilityPolicy.Always;
    // WebView callbacks can arrive while the native window is processing an
    // input message. Keep native drag startup serialized and defer it to the
    // Avalonia UI queue so WM_NCLBUTTONDOWN is never entered re-entrantly.
    private int _overlayNativeDragPending;
    private bool _shadowPresentationReady;
    private bool _shadowPresentationVisible;
    private bool _updatingLanguageSelector;
    private bool _isClosing;
    private bool _windowClosed;
    private bool _overlayWindowVisible = true;
    private readonly Window _floatingWindow;
    private readonly Border _floatingHost = new() { Background = Brushes.Transparent };
    private Border ActiveBrowserHost => _overlayMode ? _floatingHost : BrowserHost;
    private LauncherSkinPreview? _launcherPreview;
    private LauncherSkinPreview? _homeSkinPreview;
    private bool _togglingOverlay;
    private bool _controlsEnabled;
    private long _nextOverlayLayoutId;
    private long _activeOverlayLayoutId;
    private long _lastOverlayGeometrySequence;
    private Size? _overlayViewportLimit;
    private Size? _lastOverlayClientSize;

    internal DesktopStartupCheck? DesktopCheck
    {
        get; init;
    }

    public MainWindow()
    {
        AppLogger.ErrorRaised += AppLogger_ErrorRaised;
        InitializeComponent();
        NavigationBar.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < 760;
            Grid.SetRow(OverlayButton, compact ? 1 : 0);
            Grid.SetColumnSpan(LauncherTabs, compact ? 2 : 1);
        };
        if (Screens.Primary is { } screen)
        {
            var available = screen.WorkingArea.Size.ToSize(screen.Scaling);
            Width = Math.Min(Width, Math.Min(available.Width, available.Height * 16 / 9));
            Height = Width * 9 / 16;
        }
        _widgetRecoveryTimer.Tick += WidgetRecoveryTimer_Tick;
        _overlaySurfaceLiveness = new OverlaySurfaceLivenessMonitor(
            TimeSpan.FromSeconds(1),
            RequestOverlayFrame,
            RecoverFrozenOverlaySurface,
            recoveryFailed: exception =>
                AppLogger.Error("Recovering frozen overlay surface", exception, userVisible: false));
        _offscreenFrameObserver = new OffscreenWebViewFrameObserver(
            _overlaySurfaceLiveness.ObserveFrame,
            exception => AppLogger.Debug("Observing offscreen WebView frames", exception.Message));
        _overlaySurfaceWatchdogTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _overlaySurfaceWatchdogTimer.Tick += (_, _) => _overlaySurfaceLiveness.Check();
        // The launcher is an ordinary opaque window. Keep its WebView2 on the
        // regular child-HWND path so the first document paint is not dependent
        // on the offscreen compositor being attached during Window.Opened.
        // Transparent overlay and headless surfaces opt into offscreen mode
        // explicitly below.
        Browser = CreateBrowser((IBrush)this.FindResource("GraphiteCanvas")!, offscreen: false);
        _presentation = new OverlayPresentationService(_presetCatalog,
            CustomWidgetSkins.IsEnabled ? _customWidgetSkins : null);
        _folderSkinPresentation = new(_presentation, _folderSkins);
        _presentationDelivery = new OverlayPresentationDeliveryController(
            PublishDesktopSnapshotAsync,
            _ => Task.CompletedTask,
            () => { },
            desktopPublishFailed: exception =>
            {
                SetNativeBrowserReady(false);
                ReportWidgetFailure(L("widget_error.runtime"), exception.ToString());
            },
            desktopPublishTimeout: _overlayFrameTimeout,
            dispatchDesktop: action => Dispatcher.UIThread.Post(action));
        BrowserHost.Child = Browser;
        RootGrid.Children.Remove(MacOverlayToolbar);
        DockPanel.SetDock(MacOverlayToolbar, Dock.Top);
        _floatingWindow = new Window
        {
            Title = "Mania Map Analyzer Overlay",
            Icon = Icon,
            WindowDecorations = WindowDecorations.None,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Topmost = true,
            CanResize = false,
            ShowActivated = false,
            MinWidth = 120,
            MinHeight = 80,
            Content = new DockPanel { Children = { MacOverlayToolbar, _floatingHost } }
        };
        _floatingWindow.Closing += (_, args) =>
        {
            if (_isClosing || args.CloseReason == WindowCloseReason.ApplicationShutdown)
            {
                return;
            }
            args.Cancel = true;
            LeaveOverlayMode();
        };
        _windowsOverlay = new WindowsOverlayController(_floatingWindow);
        if (OperatingSystem.IsMacOS())
        {
            _macOverlay = new MacOverlayWindowController(_floatingWindow);
        }

        _overlayWindow = _macOverlay is not null ? _macOverlay : new WindowsOverlayWindowAdapter(_windowsOverlay);
        _windowsOverlay.ExitRequested += (_, _) => LeaveOverlayMode();
        _windowsOverlay.ClickThroughChanged += enabled => Browser.IsHitTestVisible = !enabled;
        _windowsOverlay.InteractionChanged += _ => UpdateOverlayVisibility();
        _floatingWindow.PositionChanged += (_, _) => UpdateOverlayViewport();
        _floatingWindow.ScalingChanged += (_, _) => UpdateOverlayViewport();
        _windowsOverlay.OsuProcessChanged += running =>
        {
            if (running || !_overlayMode)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                ReturnToLauncherAfterGameExit(
                    "status.osu_closed");
            });
        };
        _windowsOverlay.OsuWindowPresenceChanged += present =>
        {
            if (present || !_overlayMode)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                ReturnToLauncherAfterGameExit(
                    "status.osu_closed");
            });
        };
        _windowsOverlay.OsuWindowMinimizedChanged += minimized =>
        {
            if (_overlayMode)
            {
                ApplyOverlayWindowAppearance(minimized);
                UpdateOverlayVisibility();
            }
        };
        _overlaySurfaceWatchdogTimer.Start();
        Opened += async (_, _) =>
        {
            try
            {
                await InitializeAsync();
                // Navigation can complete before the first native snapshot
                // arrives. Store the visible launcher state independently so
                // the publisher can flush that snapshot as soon as the
                // document reports ready, even if the initial navigation
                // happened during the Opened lifecycle transition.
                if (!_overlayMode && IsVisible)
                {
                    SetNativePresentationVisible(true);
                }
            }
            catch (Exception exception)
            {
                AppLogger.Error("Initializing application", exception);
                DesktopCheck?.Fail();
            }
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _windowClosed = true;
        _isClosing = true;
        if (_overlayMode)
        {
            LeaveOverlayMode();
        }
        _launcherPreview?.Dispose();
        _homeSkinPreview?.Dispose();
        InvalidateHomeCatalog();
        HomeScreen.CancelInspection();
        ProgressView.Stop();
        SaveFarmTarget();
        _replayImportStop?.Cancel();
        _setupWork?.Stop();
        _ = ObserveControllerDisposeAsync(StopLazerCalculatorAsync());
        _documentLifetime.Cancel();
        _documentLifetime.Dispose();
        _ = ObserveControllerDisposeAsync(_folderSkinPresentation.DisposeAsync().AsTask());
        AppLogger.ErrorRaised -= AppLogger_ErrorRaised;
        _widgetRecoveryTimer.Stop();
        if (_localSession is { } tracker)
        {
            _localSession = null;
            _ = ObserveControllerDisposeAsync(tracker.DisposeAsync().AsTask());
        }
        _overlaySurfaceWatchdogTimer.Stop();
        _overlaySurfaceLiveness.Reset();
        _offscreenFrameObserver.Dispose();
        BeginNativePresentationSession();
        if (OperatingSystem.IsMacOS())
        {
            ReleaseMacOverlay(windowIsOpen: false);
        }

        foreach (var browser in new[] { Browser, _macLauncherBrowser, _macFloatingBrowser }.OfType<WidgetWebView>().Distinct())
        {
            RetireBrowser(browser);
        }

        _windowsOverlay.Dispose();
        _floatingWindow.Close();
        _overlayTiming?.WriteSummary();
        _updates.Dispose();
        base.OnClosed(e);
    }

    private WidgetWebView CreateBrowser(IBrush background, bool offscreen)
    {
        var browser = new WidgetWebView
        {
            Background = background
        };
        browser.EnvironmentRequested += (_, args) =>
        {
            if (offscreen && args is WindowsWebView2EnvironmentRequestedEventArgs webView2)
            {
                // A WebView2 child HWND cannot be composed reliably into a
                // transparent, click-through top-level window. Only the
                // overlay needs this offscreen path; using it for the opaque
                // launcher can leave a valid DOM on an unpainted surface.
                webView2.ExperimentalOffscreen = true;
            }
        };
        browser.NavigationStarted += Browser_NavigationStarted;
        browser.NavigationCompleted += Browser_NavigationCompleted;
        browser.AdapterDestroyed += Browser_AdapterDestroyed;
        browser.ProcessTerminated += Browser_ProcessTerminated;
        browser.WebMessageReceived += Browser_WebMessageReceived;
        browser.NewWindowRequested += Browser_NewWindowRequested;
        if (offscreen)
        {
            browser.AdapterCreated += (_, args) => OverlayBrowserAdapterCreated(browser, args);
        }
        return browser;
    }

    private NativeWebView CreateHeadlessBrowser(Border host)
    {
        var browser = new WidgetWebView
        {
            Background = Brushes.Transparent,
            Focusable = false,
            IsHitTestVisible = false
        };
        browser.EnvironmentRequested += (_, args) =>
        {
            if (args is WindowsWebView2EnvironmentRequestedEventArgs webView2)
            {
                // Headless analysis has no visible native surface and must
                // always use the offscreen WebView2 path.
                webView2.ExperimentalOffscreen = true;
            }
        };
        host.Child = browser;
        return browser;
    }

    private void ReplaceBrowser(IBrush background, bool offscreen)
    {
        _overlaySurfaceLiveness.Reset();
        _offscreenFrameObserver.Detach();
        InvalidateBrowserNavigation();
        BeginNativePresentationSession();
        RetireBrowser(Browser);
        Browser = CreateBrowser(background, offscreen);
    }

    private void RecreateOverlayBrowser()
    {
        // The offscreen WebView2 compositor can retain the last launcher frame
        // when the existing NativeWebView is moved into the transparent overlay
        // HWND. Recreating the control gives the overlay a fresh composition
        // surface, while the providers created by the headless controller keep
        // resolving the current Browser instance. Keep it detached until the
        // overlay HWND has its final size/styles; attaching a WebView2 surface
        // while Avalonia is still resizing the transparent window can fail in
        // SizeChangedCore and leave the first page visually blank until reload.
        ReplaceBrowser(Brushes.Transparent, offscreen: true);
    }

    private void OverlayBrowserAdapterCreated(NativeWebView browser, WebViewAdapterEventArgs args)
    {
        if (!_overlayMode || _isClosing || !ReferenceEquals(browser, Browser))
        {
            return;
        }

        if (!_offscreenFrameObserver.Attach(args.TryGetPlatformHandle()))
        {
            AppLogger.Warning(
                "Observing offscreen WebView frames",
                "The composition adapter does not expose a frame heartbeat; automatic surface recovery is unavailable.");
        }

        UpdateOverlaySurfaceLiveness();
    }

    private void Browser_AdapterDestroyed(object? sender, WebViewAdapterEventArgs args)
    {
        _offscreenFrameObserver.Detach(args.TryGetPlatformHandle());
        if (!_isClosing && ReferenceEquals(sender, Browser))
        {
            _overlaySurfaceLiveness.Reset();
            InvalidateBrowserNavigation();
            ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
        }
    }

    private void UpdateOverlaySurfaceLiveness()
    {
        _overlaySurfaceLiveness.SetExpected(
            !_isClosing &&
            _overlayMode &&
            _shadowPresentationReady &&
            _shadowPresentationVisible &&
            _offscreenFrameObserver.IsAttached);
    }

    private void RequestOverlayFrame()
    {
        AppLogger.Debug("Resuming overlay compositor", $"No native frame arrived. Beatmap={DisplayedBeatmapId}.");
        _offscreenFrameObserver.RequestNextFrame();
    }

    private void RecoverFrozenOverlaySurface()
    {
        if (_isClosing ||
            !_overlayMode ||
            !_shadowPresentationReady ||
            !_shadowPresentationVisible ||
            !ReferenceEquals(ActiveBrowserHost.Child, Browser))
        {
            return;
        }

        var details = FormattableString.Invariant(
            $"The native compositor did not resume after a frame request. View={Browser.InstanceId}.");
        ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.frozen") + Environment.NewLine + details);
    }

    private static async Task ObserveControllerDisposeAsync(Task disposeTask)
    {
        try
        {
            await disposeTask.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLogger.Error("Disposing headless analysis controller", exception, userVisible: false);
        }
    }

    private void AppLogger_ErrorRaised(object? sender, AppLogEntry entry)
    {
        if (!entry.UserVisible)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var statusPrefix = entry.Level == "WARN"
                ? L("status.warning_prefix")
                : L("status.error_prefix");
            var status = statusPrefix + entry.Operation + " — " + entry.Message;
            _model?.SetStatus(status);
            if (_initialized)
            {
                RememberWidgetError(entry.Operation, entry.Message, entry.Exception);
            }
        });
    }

    private async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _model = DataContext as MainViewModel ?? throw new InvalidOperationException("Main view model is unavailable.");
        ProgressView.ChangeClient(LocalLibrary.OsuMania);
        ManiaMapAnalyzerOverlay.UiText.Initialize(_model.Settings.Language);
        InitializeHome();
        LauncherAccent.Resolve(_model.Settings.LauncherAccent).Apply();
        InitializeLanguageSelector();
        ApplyLanguage();
        InitializeSkinSelector();
        if (UiText.LoadError is { } localizationError)
        {
            if (DesktopCheck is not null)
            {
                throw new InvalidOperationException("The launcher could not load its localization resources.", localizationError);
            }

            _model.SetStatus(L("dialog.language_resource_error"));
            ShowMessagePage(L("dialog.error.title"), L("dialog.language_resource_error"), true);
        }
        SetControlsEnabled(false);
        var preparationTitle = L("dialog.prepare.title");
        var preparationMessage = L("dialog.prepare.message");
        if (DesktopCheck is { } check)
        {
            LauncherTabs.SelectedItem = WidgetTab;
            if (CanLaunchLazer && !Equals(RestartButton.Content, L("tracker.launch_lazer")))
            {
                throw new InvalidOperationException("The osu!lazer launch button is unavailable.");
            }

            await check.VerifyAsync(this, () => Browser, preparationTitle,
                () => ShowMessagePage(preparationTitle, preparationMessage, false),
                () =>
                {
                    _localFrame = DesktopStartupCheck.TrackerFixture;
                    NavigateCurrentAnalysis();
                }, async verifiedBrowser =>
                {
                    if (!CustomWidgetSkins.IsEnabled)
                    {
                        await DesktopStartupCheck.VerifyBuiltInSkinMenuAsync(SkinSelector, verifiedBrowser,
                            BuiltInSkinFolders.ResolveId(_model.Settings), DefaultSkin, ClassicSkin, RadarSkin, ManiaTrackerLikeSkin, LazerGraphiteSkin);
                        await DesktopStartupCheck.VerifyFolderSkinAsync(SkinSelector, verifiedBrowser, ReloadFolderSkinOptions);
                    }
                    else if (OperatingSystem.IsWindows())
                    {
                        await check.VerifyCustomSkinMenuAsync(SkinSelector, CustomSkinOption);
                    }

                    if (check.VerifyLazerRating)
                    {
                        await VerifyLazerRatingAsync();
                        if (OperatingSystem.IsWindows())
                        {
                            await VerifyIndependentOverlayAsync();
                        }
                    }
                    else if (OperatingSystem.IsMacOS())
                    {
                        await VerifyMacOverlayAsync();
                    }
                });
            return;
        }

        ProgressView.ApplyInitialSetup(_model.Settings.Setup, _model.Settings.CurrentFarmTarget);
        if (_model.Settings.Setup?.ShowOnLaunch == true)
        {
            await ShowInitialSetupAsync();
        }
        if (_isClosing)
        {
            return;
        }
        var loadProgress = ProgressView.LoadAsync(_model.Settings.ReplayPlayerName);
        await StartLocalSessionAsync();
        await loadProgress;
        if (_isClosing)
        {
            return;
        }
        var update = await _updates.CheckLauncherAsync();
        if (!_isClosing)
        {
            await OfferLauncherUpdateAsync(update);
        }
    }

    private async Task<bool> OfferLauncherUpdateAsync(UpdateResult result)
    {
        if (result.LauncherUpdateAvailable)
        {
            if (_updates.SupportsSelfUpdate)
            {
                var accept = await ConfirmAsync(L("dialog.update_available.title"),
                    UiText.Format("dialog.update_available.message", result.LatestLauncherVersion));
                if (accept && _updates.StartSelfUpdate())
                {
                    Close();
                    return true;
                }
            }
            else
            {
                await InfoAsync(L("dialog.update_available.title"),
                    UiText.Format("dialog.update_available.manual_message", result.LatestLauncherVersion));
            }
        }
        return false;
    }

    private void ReturnToLauncherAfterGameExit(string statusKey)
    {
        if (!_overlayMode || _localFrame?.View.GameClient == "etterna")
        {
            return;
        }

        try
        {
            LeaveOverlayMode();
            _model?.SetStatus(L(statusKey));
        }
        catch (Exception exception)
        {
            AppLogger.Error("Returning to launcher after game exit", exception);
        }
    }

    private void ApplyLanguage()
    {
        if (_model is null)
        {
            return;
        }

        Title = L("window.title");
        LauncherCaption.Refresh();
        _model.RefreshActiveGameClientLabel();
        SkinLabel.Text = L("launcher.skin");
        SettingsTabLabel.Text = L("launcher.settings");
        InitialSetupButton.Content = L("setup.title");
        LanguageLabel.Text = L("button.language");
        AccentLabel.Text = L("launcher.accent");
        // Recreate localized items while preserving the saved choice.
        var accents = LauncherAccent.Choices;
        AccentSelector.ItemsSource = accents;
        AccentSelector.SelectedItem = accents.FirstOrDefault(a => a.Id == _model.Settings.LauncherAccent) ?? accents[0];
        SkinFilesLabel.Text = L("launcher.skin_files");
        PreviewLabel.Text = L("launcher.preview");
        DefaultName.Text = L("launcher.skin_map_card");
        DefaultDescription.Text = L("launcher.default_description");
        ClassicName.Text = L("launcher.skin_classic");
        ClassicDescription.Text = L("launcher.classic_description");
        RadarName.Text = L("launcher.skin_radar");
        RadarDescription.Text = L("launcher.radar_description");
        TrackerSkinName.Text = L("launcher.skin_mania_tracker_like");
        TrackerSkinDescription.Text = L("launcher.tracker_description");
        GraphiteDescription.Text = L("launcher.graphite_description");
        CustomSkinOption.Content = L("custom_skin.menu");
        OpenSkinsFolderButton.Content = L("folder_skin.open");
        OpenBuiltInSkinsButton.Content = L("folder_skin.originals");
        RefreshSkinsButton.Content = L("folder_skin.refresh");
        UpdateOverlayButton();
        MacOverlayDragLabel.Text = L("overlay.mac.drag");
        MacOverlayLockButton.Content = L("overlay.mac.lock");
        MacOverlayExitButton.Content = L("overlay.mac.back");
        ApplyLocalGameLabels();
        CopyPngButton.Content = L("widget_png.button");
        ExportLogButton.Content = L("log.export");
        CopyErrorButton.Content = L("widget_error.copy");
        ExportLogButton.IsEnabled = StorageProvider.CanSave;
        RefreshWidgetPngButton();
        UpdateReconnectButton();
        RefreshLanguageSelector();
    }

    private void AccentSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model is null || AccentSelector.SelectedItem is not LauncherAccent accent ||
            _model.Settings.LauncherAccent == accent.Id)
        {
            return;
        }
        accent.Apply();
        _model.Settings.LauncherAccent = accent.Id;
        _model.SaveSettings();
    }

    private void InitializeLanguageSelector()
    {
        _updatingLanguageSelector = true;
        try
        {
            LanguageSelector.ItemsSource = UiText.Languages;
            RefreshLanguageSelector();
        }
        finally
        {
            _updatingLanguageSelector = false;
        }
    }

    private void RefreshLanguageSelector()
    {
        if (LanguageSelector is null)
        {
            return;
        }

        _updatingLanguageSelector = true;
        try
        {
            LanguageSelector.SelectedItem = UiText.Languages.FirstOrDefault(language =>
                string.Equals(language.Id, UiText.CurrentLanguage, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _updatingLanguageSelector = false;
        }
    }

    private string L(string key) => ManiaMapAnalyzerOverlay.UiText.Get(key);

    private void SetControlsEnabled(bool enabled, bool keepRestart = false)
    {
        _controlsEnabled = enabled;
        UpdateOverlayButton();
        RestartButton.IsEnabled = enabled || keepRestart;
    }

    private void ShowMessagePage(string title, string message, bool error)
    {
        var color = LauncherAccent.Resolve(_model?.Settings.LauncherAccent).Color;
        var accent = error ? "#E8A5AA" : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        var safeTitle = System.Net.WebUtility.HtmlEncode(title);
        var safeMessage = System.Net.WebUtility.HtmlEncode(message).Replace("\n", "<br>");
        var loadingCss = (_presetCatalog.ReadRuntimeAsset("loading.css") ?? string.Empty)
            .Replace("var(--overlay-accent)", accent, StringComparison.Ordinal);
        var html = "<!doctype html><html><head><meta charset='utf-8'><style>" + loadingCss + "</style></head><body><div class='box'><div class='ring" + (error ? " error" : "") + "'></div><h1>" + safeTitle + "</h1><p>" + safeMessage + "</p></div></body></html>";
        try
        {
            // NavigateToString also replaces the document. Invalidate any
            // pending analysis navigation so its continuation cannot mark
            // this error page as a ready analyzer document.
            _analysisNavigationRequested = false;
            InvalidateBrowserNavigation();
            Browser.NavigateToString(html, new Uri("http://local-overlay.invalid/"));
        }
        catch (Exception exception)
        {
            AppLogger.Error("Showing error page", exception, userVisible: false);
        }
    }

    private void Browser_NavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (!_isClosing && !e.Cancel && ReferenceEquals(sender, Browser) &&
            _widgetDocument is { } document && !_folderSkinPresentation.IsSkinFrame(e.Request) && document.CanComplete(e.Request))
        {
            AppLogger.Debug("WebView navigation", $"View {Browser.InstanceId}, document {document.Generation} started.");
        }
    }

    private async void Browser_NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (_isClosing || sender is not WidgetWebView browser || !ReferenceEquals(browser, Browser) ||
            _widgetDocument is not { } document || _analysisDocumentLoaded ||
            _folderSkinPresentation.IsSkinFrame(e.Request) || !document.CanComplete(e.Request) || browser.TryGetPlatformHandle() is null)
        {
            return;
        }

        if (!e.IsSuccess)
        {
            AppLogger.Debug("WebView navigation", $"View {browser.InstanceId}, document {document.Generation}: unsuccessful completion.");
            if (e.Request == document.Address)
            {
                ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
            }
            return;
        }

        var adapterGeneration = browser.AdapterGeneration;
        var lifetime = _documentLifetime.Token;
        try
        {
            var result = await browser.RunScriptAsync(document.ReadyProbe).WaitAsync(lifetime);
            if (!IsCurrentDocument(browser, document, adapterGeneration) || _analysisDocumentLoaded || result?.Trim('"') != "true")
            {
                return;
            }

            AppLogger.Debug("WebView navigation", $"View {browser.InstanceId}, document {document.Generation} completed.");
            _analysisDocumentLoaded = true;
            await ApplyPresentationAsync(_model?.Settings ?? new LauncherSettings(), _overlayMode, lifetime);
        }
        catch (Exception) when (!IsCurrentDocument(browser, document, adapterGeneration))
        {
            // The next document owns readiness and recovery.
        }
        catch (Exception exception)
        {
            // Some adapters report a completion for the previous document while the new
            // one is loading. Its deadline owns recovery if a valid completion never arrives.
            AppLogger.Debug("Checking WebView navigation", $"View {browser.InstanceId}: {exception.GetType().Name}.");
        }
    }

    private void Browser_NewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e) => e.Handled = true;

    private void Browser_WebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (_isClosing || !_analysisDocumentLoaded || !ReferenceEquals(sender, Browser) ||
            _widgetDocument?.ReadMessage(e.Body) is not { } message)
        {
            return;
        }

        try
        {
            HandleBrowserWebMessage(message);
        }
        catch (Exception exception) { ReportWidgetFailure(L("widget_error.runtime"), exception.ToString()); }
    }

    private void HandleBrowserWebMessage(string message)
    {
        if (_folderSkinPresentation.AcceptStatus(message))
        {
            return;
        }
        if (string.Equals(message, "overlay:native-drag", StringComparison.Ordinal))
        {
            HandleNativeOverlayDrag();
            return;
        }

        if (message.StartsWith("overlay:error:", StringComparison.Ordinal))
        {
            ReportWidgetFailure(L("widget_error.runtime"), Uri.UnescapeDataString(message[14..]));
            return;
        }
        if (!_overlayMode)
        {
            return;
        }

        if (message == "overlay:focus:1")
        {
            _windowsOverlay.SetOsuFocused(true);
            return;
        }
        if (message == "overlay:focus:0")
        {
            _windowsOverlay.SetOsuFocused(false);
            return;
        }
        if (message.StartsWith(OverlayGeometry.Prefix, StringComparison.Ordinal) &&
            OverlayGeometry.TryRead(message[OverlayGeometry.Prefix.Length..], _activeOverlayLayoutId,
                _lastOverlayGeometrySequence, out var geometry))
        {
            ApplyOverlayGeometry(geometry);
        }
    }

    private void HandleNativeOverlayDrag()
    {
        if (!OperatingSystem.IsWindows() || Volatile.Read(ref _overlayNativeDragPending) != 0 ||
            Interlocked.Exchange(ref _overlayNativeDragPending, 1) != 0)
        {
            return;
        }

        try
        {
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    // The pointer event may have been queued just before the
                    // overlay was left or input protection was re-enabled.
                    // Re-check both states on the UI thread before touching
                    // the native HWND.
                    if (!_overlayMode || !_windowsOverlay.IsInteractionAllowed)
                    {
                        return;
                    }

                    _windowsOverlay.BeginDrag();
                }
                catch (Exception exception)
                {
                    AppLogger.Error("Starting native overlay drag", exception, userVisible: false);
                }
                finally
                {
                    Volatile.Write(ref _overlayNativeDragPending, 0);
                }
            });
        }
        catch (Exception exception)
        {
            Volatile.Write(ref _overlayNativeDragPending, 0);
            AppLogger.Error("Queueing native overlay drag", exception, userVisible: false);
        }
    }

    private void InvalidateBrowserNavigation()
    {
        Interlocked.Increment(ref _browserNavigationGeneration);
        _widgetDocument = null;
        var previous = _documentLifetime;
        _documentLifetime = new CancellationTokenSource();
        _analysisDocumentLoaded = false;
        _activeOverlayLayoutId = 0;
        _overlayViewportLimit = null;
        SetNativeBrowserReady(false);
        DiscardDocumentRecovery();
        previous.Cancel();
        previous.Dispose();
    }

    private async Task CheckDocumentReadyAsync(CancellationToken lifetime)
    {
        try
        {
            await Task.Delay(_documentLoadTimeout, lifetime);
            if (!lifetime.IsCancellationRequested && !_shadowPresentationReady && CanRecoverWidget())
            {
                AppLogger.Warning("WebView navigation", $"View {Browser.InstanceId}, document {_widgetDocument?.Generation} did not finish loading.");
                ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
    }

    private async Task ApplyPresentationAsync()
    {
        if (_model is null || !_analysisDocumentLoaded || _isClosing)
        {
            return;
        }

        await ApplyPresentationAsync(_model.Settings, _overlayMode, _documentLifetime.Token);
    }

    private async Task ApplyPresentationAsync(
        LauncherSettings settings,
        bool presentationOverlayMode,
        CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _presentationLifetime?.Cancel();
        _presentationLifetime = request;
        cancellationToken = request.Token;
        var entered = false;
        try
        {
            await _presentationGate.WaitAsync(cancellationToken);
            entered = true;
            cancellationToken.ThrowIfCancellationRequested();
            var browser = Browser;
            if (_widgetDocument is not { } document || !_analysisDocumentLoaded)
            {
                return;
            }

            var adapterGeneration = browser.AdapterGeneration;
            SetNativeBrowserReady(false);
            var layoutId = presentationOverlayMode ? ++_nextOverlayLayoutId : 0;
            Size? limit = presentationOverlayMode
                ? OverlaySizingModel.ViewportLimit(GetOverlayWorkArea(), OverlayDesktopScaling, OverlayToolbarHeight)
                : null;
            var scripts = await _folderSkinPresentation.BuildAsync(settings, presentationOverlayMode, layoutId, limit, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (scripts is null || !IsCurrentDocument(browser, document, adapterGeneration))
            {
                return;
            }
            UpdateHomeSkinPreview(settings);
            if (presentationOverlayMode && _launcherPreview is { } preview)
            {
                preview.Mount(_folderSkinPresentation, settings, _presentation.ReadTrackerDocument());
            }
            await browser.RunScriptAsync(document.Guard(scripts.SetupScript)).WaitAsync(_documentLoadTimeout, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentDocument(browser, document, adapterGeneration))
            {
                return;
            }

            _activeOverlayLayoutId = layoutId;
            _lastOverlayGeometrySequence = 0;
            _overlayViewportLimit = limit;
            await browser.RunScriptAsync(document.Guard(scripts.ObserverScript)).WaitAsync(_documentLoadTimeout, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentDocument(browser, document, adapterGeneration))
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_localFrame is { } tracker)
            {
                SubmitLocalView(tracker);
            }
            var mounted = await _folderSkinPresentation.Ready.WaitAsync(_documentLoadTimeout, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentDocument(browser, document, adapterGeneration))
            {
                return;
            }
            if (!mounted)
            {
                ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
                return;
            }
            DiscardDocumentRecovery(onlyLoadingFailures: true);
            SetNativeBrowserReady(true);
            SetNativePresentationVisible(_overlayMode ? _overlayWindowVisible && _floatingWindow.Opacity > 0 : IsVisible);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // A replaced WebView may finish with a platform exception after cancellation.
        }
        catch (Exception exception)
        {
            ReportWidgetFailure(L("widget_error.presentation_failed"), exception.ToString());
        }
        finally
        {
            if (ReferenceEquals(_presentationLifetime, request))
            {
                _presentationLifetime = null;
            }

            if (entered)
            {
                _presentationGate.Release();
            }
        }
    }

    private void ApplyOverlayWindowAppearance(bool osuMinimized)
    {
        if (!_overlayMode)
        {
            return;
        }

        // Keep the top-level surface transparent so only the widget card is
        // visible over osu!. The WebView uses the offscreen composition mode
        // requested in CreateBrowser, which keeps its transparent backing
        // surface paintable instead of exposing a solid HWND rectangle.
        IBrush background = Brushes.Transparent;
        _floatingWindow.Background = background;
        _floatingHost.Background = background;
        Browser.Background = background;
        _floatingWindow.Opacity = _overlayWindowVisible ? GetOverlayOpacity() : 0;

        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayMode && _overlayWindow.IsMinimized == osuMinimized)
            {
                try
                {
                    _windowsOverlay.ReapplyNativeState(_overlayWindowVisible);
                    _floatingHost.InvalidateVisual();
                    Browser.InvalidateVisual();
                }
                catch (Exception exception)
                {
                    AppLogger.Error("Reapplying overlay native state after osu! window change", exception, userVisible: false);
                }
            }
        });
    }

    private async void Restart_Click(object? sender, RoutedEventArgs e)
    {
        if (_model is not { } model || _manualRestartInProgress || _recoveringWidget)
        {
            return;
        }

        _manualRestartInProgress = true;
        _widgetRecoveryTimer.Stop();
        _widgetRecovery.Reset();
        _macRecoveryAttempts = 0;
        if (ReferenceEquals(_failedWidgetBrowser, Browser))
        {
            ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.process_exited"));
        }
        try
        {
            if (CanLaunchLazer)
            {
                await LaunchLazerAsync(model);
            }
            else
            {
                await StartLocalSessionAsync();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Error("Restarting launcher components", exception);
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

    private void LanguageSelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model is null || _updatingLanguageSelector || LanguageSelector.SelectedItem is not LanguageOption selected)
        {
            return;
        }

        UiText.Initialize(selected.Id);
        _model.Settings.Language = UiText.CurrentLanguage;
        _model.SaveSettings();
        ApplyLanguage();
        UpdateLocalStatus(_localFrame);
        NavigateCurrentAnalysis();
    }

    private void UpdateOverlayButton()
    {
        OverlayButtonLabel.Text = L(_overlayMode ? "launcher.close_overlay" : "launcher.open_overlay");
        CloseOverlayIcon.IsVisible = _overlayMode;
        ToolTip.SetTip(OverlayButton, _overlayMode && OperatingSystem.IsWindows() && !_windowsOverlay.HotkeysAvailable
            ? L("dialog.hotkey.message") : null);
        OverlayButton.IsEnabled = !_togglingOverlay && (_overlayMode || _controlsEnabled);
    }

    private async void Overlay_Click(object? sender, RoutedEventArgs e)
    {
        if (_togglingOverlay)
        {
            return;
        }
        _togglingOverlay = true;
        UpdateOverlayButton();
        try
        {
            if (_overlayMode)
            {
                LeaveOverlayMode();
            }
            else
            {
                await EnterOverlayModeAsync();
            }
        }
        catch (Exception exception)
        {
            LeaveOverlayMode();
            AppLogger.Error("Changing overlay visibility", exception);
        }
        finally
        {
            _togglingOverlay = false;
            UpdateOverlayButton();
        }
    }

    private async Task EnterOverlayModeAsync()
    {
        if (_model is null || _overlayMode || _isClosing)
        {
            return;
        }
        if (_model.Settings.OverlayHintVersion < 3 && DesktopCheck is null)
        {
            await InfoAsync(L("dialog.overlay.title"), L(_macOverlay is not null ? "overlay.mac.hint" : "dialog.overlay.message"));
            if (_isClosing)
            {
                return;
            }
            _model.Settings.OverlayHintVersion = 3;
            _model.SaveSettings();
        }

        _overlayMode = true;
        _overlayWidgetSized = false;
        _overlayPlayStateKnown = false;
        _overlaySuppressedByPolicy = false;
        _overlayVisibilityPolicy = ResolveOverlayVisibilityPolicy();
        _overlayWindowVisible = true;
        UpdateOverlayButton();
        AppLogger.Debug("Overlay transition", $"Entering overlay. Launcher view {Browser.InstanceId}.");
        if (_macOverlay is not null)
        {
            if (ReferenceEquals(_failedWidgetBrowser, Browser))
            {
                ReplaceBrowser(BrowserHost.Background ?? Brushes.Black, offscreen: false);
            }

            _macLauncherBrowser = Browser;
            _macFloatingBrowser ??= CreateBrowser(Brushes.Transparent, offscreen: false);
            SwitchMacPresentationBrowser(_macFloatingBrowser);
        }
        else
        {
            RecreateOverlayBrowser();
        }

        _launcherPreview = new LauncherSkinPreview(BrowserHost, WidgetContent.IsVisible, RefreshWidgetPngButton, _macLauncherBrowser);
        ApplyOverlayWindowAppearance(_overlayWindow.IsMinimized);

        var scale = Math.Clamp(_model.Settings.OverlayScalePercent, 50, 180) / 100d;
        var baseSize = _folderSkinPresentation.InitialSize;
        PixelPoint? savedPosition = _model.Settings.OverlayX > -30000 && _model.Settings.OverlayY > -30000
            ? new PixelPoint(_model.Settings.OverlayX, _model.Settings.OverlayY)
            : null;
        var savedScreen = savedPosition is { } saved ? Screens.ScreenFromPoint(saved) : null;
        var workArea = savedScreen?.WorkingArea ?? GetOverlayWorkArea();
        var dpiScale = savedScreen?.Scaling ?? RenderScaling;
        var initialCardSize = OverlaySizingModel.FitSize(
            new Size(baseSize.Width * scale, baseSize.Height * scale),
            OverlaySizingModel.ViewportLimit(workArea, dpiScale, OverlayToolbarHeight));
        var initialSize = new Size(initialCardSize.Width, initialCardSize.Height + OverlayToolbarHeight);
        _floatingWindow.Width = initialSize.Width;
        _floatingWindow.Height = initialSize.Height;
        _lastOverlayClientSize = initialSize;
        var initialPosition = savedPosition ??
            new PixelPoint(workArea.Right - (int)Math.Ceiling(initialSize.Width * dpiScale) - 18, workArea.Y + 18);
        _floatingWindow.Position = OverlaySizingModel.FitPosition(initialPosition, initialSize, initialSize, workArea, dpiScale);
        if (!_floatingWindow.IsVisible)
        {
            _floatingWindow.Show();
        }
        if (OperatingSystem.IsMacOS())
        {
            EnterMacOverlay();
        }
        else if (OperatingSystem.IsWindows())
        {
            if (!_windowsOverlay.RegisterHotkeys())
            {
                AppLogger.Warning("Registering overlay shortcuts", L("dialog.hotkey.message"));
            }
            _windowsOverlay.Enter();
            _windowsOverlay.ReapplyNativeState(visible: true);
        }
        UpdateOverlayButton();
        UpdateOverlayVisibility();
        if (!ReferenceEquals(_floatingHost.Child, Browser))
        {
            _floatingHost.Child = Browser;
        }
        NavigateCurrentAnalysis();
        if (_localFrame is { } tracker)
        {
            ApplyLocalGameplay(tracker);
        }
    }

    private void LeaveOverlayMode()
    {
        if (!_overlayMode || _model is null)
        {
            return;
        }

        try
        {
            SaveOverlayBounds();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving overlay bounds", "Could not save launcher settings.", exception);
        }
        _overlayMode = false;
        _lastOverlayClientSize = null;
        _overlayWidgetSized = false;
        _overlayPlayStateKnown = false;
        _overlayIsPlaying = false;
        _overlayIsPaused = null;
        Volatile.Write(ref _overlayNativeDragPending, 0);
        if (OperatingSystem.IsMacOS())
        {
            ReleaseMacOverlay(windowIsOpen: !_isClosing);
            // NSWindow remains attached to its WebView while ordered out.
            // Window.Hide would detach the hosted native control on some backends.
            if (!_isClosing)
            {
                _macOverlay!.SetVisible(false);
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            _windowsOverlay.Leave();
        }
        if (_macOverlay is null)
        {
            _floatingWindow.Hide();
        }
        _overlayWindowVisible = false;
        _launcherPreview?.Dispose();
        _launcherPreview = null;
        UpdateOverlayButton();
        if (_isClosing)
        {
            return;
        }
        if (_macLauncherBrowser is { } launcher)
        {
            if (ReferenceEquals(_failedWidgetBrowser, Browser))
            {
                RetireBrowser(Browser);
                _macFloatingBrowser = null;
            }

            SwitchMacPresentationBrowser(launcher);
        }
        else
        {
            ReplaceBrowser((IBrush)this.FindResource("GraphiteCanvas")!, offscreen: false);
            BrowserHost.Child = Browser;
        }

        AppLogger.Debug("Overlay transition", $"Returned to launcher view {Browser.InstanceId}.");
        NavigateCurrentAnalysis();
        SetNativePresentationVisible(IsVisible && WidgetContent.IsVisible);
    }

    private async Task VerifyIndependentOverlayAsync()
    {
        SetControlsEnabled(true);
        var launcherSize = ClientSize;
        var launcherPosition = Position;
        for (int pass = 0; pass < 2; pass++)
        {
            await EnterOverlayModeAsync();
            if (!_overlayMode || !IsVisible || !Toolbar.IsVisible || ClientSize != launcherSize || Position != launcherPosition ||
                !CloseOverlayIcon.IsVisible || OverlayButtonLabel.Text != L("launcher.close_overlay") || _launcherPreview is null)
            {
                throw new InvalidOperationException("Opening the widget changed the launcher or its close button.");
            }
            await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
            await DesktopStartupCheck.VerifyTrackerCardAsync(_launcherPreview.Browser);
            if (pass == 0)
            {
                SetOverlayWindowVisibility(false);
                if (!IsVisible || !OverlayButton.IsEnabled || !CloseOverlayIcon.IsVisible)
                {
                    throw new InvalidOperationException("Hiding the widget also hid or disabled its launcher controls.");
                }
                OverlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                _floatingWindow.Close();
            }
            if (_overlayMode || !IsVisible || _floatingWindow.IsVisible || CloseOverlayIcon.IsVisible ||
                OverlayButtonLabel.Text != L("launcher.open_overlay"))
            {
                throw new InvalidOperationException("Closing the widget did not reset the launcher button.");
            }
            await DesktopStartupCheck.VerifyTrackerCardAsync(Browser);
        }
    }

    private PixelRect GetOverlayWorkArea() =>
        Screens.ScreenFromWindow(_floatingWindow.IsVisible ? _floatingWindow : this)?.WorkingArea ?? Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);

    private void ApplyOverlayGeometry(OverlayGeometry geometry)
    {
        if (_model is null || _isClosing)
        {
            return;
        }

        _lastOverlayGeometrySequence = geometry.Sequence;
        var target = new Size(geometry.ClientSize.Width, geometry.ClientSize.Height + OverlayToolbarHeight);
        var previous = _lastOverlayClientSize ?? _floatingWindow.ClientSize;
        var position = OverlaySizingModel.FitPosition(
            _floatingWindow.Position, previous, target, GetOverlayWorkArea(), OverlayDesktopScaling, geometry.Direction);
        _lastOverlayClientSize = target;
        if (_floatingWindow.ClientSize != target)
        {
            _floatingWindow.Width = target.Width;
            _floatingWindow.Height = target.Height;
        }

        if (_floatingWindow.Position != position)
        {
            _floatingWindow.Position = position;
        }

        _model.Settings.OverlayScalePercent = geometry.ScalePercent;
        if (geometry.Commit)
        {
            SaveOverlayBounds();
        }

        if (!_overlayWidgetSized)
        {
            _overlayWidgetSized = true;
            UpdateOverlayVisibility();
        }
    }

    private async void UpdateOverlayViewport()
    {
        if (!_overlayMode || _isClosing || !_analysisDocumentLoaded || _widgetDocument is not { } document || _activeOverlayLayoutId == 0)
        {
            return;
        }

        var limit = OverlaySizingModel.ViewportLimit(GetOverlayWorkArea(), OverlayDesktopScaling, OverlayToolbarHeight);
        if (_overlayViewportLimit == limit)
        {
            return;
        }

        _overlayViewportLimit = limit;
        var layoutId = _activeOverlayLayoutId;
        try
        {
            await Browser.RunScriptAsync(document.Guard(FormattableString.Invariant(
                $"window.__overlayHostRuntime?.setViewportLimit({layoutId},{limit.Width},{limit.Height});")));
        }
        catch (Exception exception)
        {
            if (_activeOverlayLayoutId == layoutId && _overlayViewportLimit == limit)
            {
                _overlayViewportLimit = null;
            }

            AppLogger.Debug("Updating overlay work area", exception.Message);
        }
    }

    private void SetOverlaySuppressedByPlay(bool isPlaying, bool? isPaused)
    {
        var visibilityPolicy = _overlayVisibilityPolicy;
        var shouldShow = OverlayVisibilityPolicy.ShouldShow(visibilityPolicy, isPlaying, isPaused);
        var suppressed = !shouldShow;
        var stateChanged = !_overlayPlayStateKnown ||
                           _overlayIsPlaying != isPlaying ||
                           _overlayIsPaused != isPaused ||
                           _overlaySuppressedByPolicy != suppressed;
        _overlayPlayStateKnown = true;
        _overlayIsPlaying = isPlaying;
        _overlayIsPaused = isPaused;
        _overlaySuppressedByPolicy = suppressed;
        UpdateOverlayVisibility();
        if (stateChanged)
        {
            LogOverlayGameplayState(visibilityPolicy, isPlaying, isPaused);
        }
    }

    private void BeginNativePresentationSession()
    {
        _presentationDelivery.BeginDesktopPresentationSession();
        _shadowPresentationReady = false;
        _shadowPresentationVisible = false;
        UpdateOverlaySurfaceLiveness();
    }

    private void SetNativeBrowserReady(bool ready)
    {
        if (OperatingSystem.IsMacOS() && _shadowPresentationReady != ready)
        {
            var now = DateTimeOffset.UtcNow;
            if (_macSurfaceReadySince is { } since && now - since >= TimeSpan.FromMinutes(1))
            {
                _macRecoveryAttempts = 0;
            }

            _macSurfaceReadySince = ready ? now : null;
        }

        _presentationDelivery.SetDesktopBrowserReady(ready);
        if (_shadowPresentationReady == ready)
        {
            UpdateOverlaySurfaceLiveness();
            return;
        }

        _shadowPresentationReady = ready;
        RefreshWidgetPngButton();
        UpdateOverlaySurfaceLiveness();
    }

    private void SetNativePresentationVisible(bool visible)
    {
        visible &= _overlayMode || WidgetContent.IsVisible;
        _presentationDelivery.SetDesktopPresentationVisible(visible);
        if (_shadowPresentationVisible == visible)
        {
            UpdateOverlaySurfaceLiveness();
            return;
        }

        _shadowPresentationVisible = visible;
        UpdateOverlaySurfaceLiveness();
    }

    private Task PublishDesktopSnapshotAsync(OverlayViewState viewState) =>
        _widgetDocument is { } document && !_isClosing && _shadowPresentationReady
            ? PublishToBrowserAsync(Browser, document, viewState, _overlayTiming)
            : Task.CompletedTask;

    internal static Task PublishToBrowserAsync(WidgetWebView browser, WidgetDocument document, OverlayViewState viewState,
        OverlayTiming? timing = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        var start = timing is null ? 0 : Stopwatch.GetTimestamp();
        string json = JsonSerializer.Serialize(viewState, _overlaySnapshotJsonOptions);
        timing?.ObserveSerialization(start, json);
        // The renderer handles the event and performs one render. Calling its
        // exported function as well would rebuild the DOM twice and cause
        // visible jitter. The publisher guarantees this is the newest frame
        // for the current browser/document session.
        var script = document.Guard("window.dispatchEvent(new CustomEvent('overlay:view-state',{detail:" + json + "}));");
        if (timing is null)
        {
            return browser.RunScriptAsync(script);
        }

        var scriptStarted = Stopwatch.GetTimestamp();
        return timing.TrackScriptAsync(browser.RunScriptAsync(script), scriptStarted);
    }

    private void UpdateOverlayVisibility()
    {
        if (!_overlayMode)
        {
            return;
        }

        // A size report is an optimization for synchronizing the native
        // window bounds, not a prerequisite for visibility. If WebView has
        // not reported its first measurement yet, the saved/default client
        // size is still a valid widget surface and must be shown in menu.
        var visible = _overlayPlayStateKnown
            ? OverlayVisibilityPolicy.ShouldShow(
                _overlayVisibilityPolicy,
                _overlayIsPlaying,
                _overlayIsPaused,
                _overlayWindow.IsMinimized)
            : _overlayWindow.IsMinimized || OverlayVisibilityPolicy.ShouldShowBeforeGameplayStateIsKnown(_overlayVisibilityPolicy);
        SetOverlayWindowVisibility(visible);
    }

    private void SetOverlayWindowVisibility(bool visible)
    {
        // The cached value is only a requested state.  It starts before the
        // native HWND exists and can also become stale when Avalonia or
        // Windows hides/shows the top-level window.  Skipping the native call
        // based on that cache can leave the launcher HWND permanently hidden
        // when entering overlay mode.
        visible |= _overlayMode && _macOverlayEditing;
        var hasNativeVisibility = OperatingSystem.IsWindows() || _macOverlay is not null;
        var actualVisible = hasNativeVisibility
            ? _overlayWindow.IsVisible
            : _floatingWindow.IsVisible;
        var expectedOpacity = visible ? GetOverlayOpacity() : 0d;
        if (_overlayWindowVisible == visible && actualVisible == visible && Math.Abs(_floatingWindow.Opacity - expectedOpacity) < 0.001)
        {
            SetNativePresentationVisible(_overlayMode && visible);
            return;
        }

        var previousOpacity = _floatingWindow.Opacity;
        try
        {
            if (hasNativeVisibility)
            {
                _overlayWindow.SetVisible(visible);
            }
            else if (visible)
            {
                _floatingWindow.Show();
            }
            else
            {
                _floatingWindow.Hide();
            }

            _floatingWindow.Opacity = visible ? GetOverlayOpacity() : 0;
            _overlayWindowVisible = visible;
            SetNativePresentationVisible(_overlayMode && visible);
        }
        catch (Exception exception)
        {
            AppLogger.Error(
                visible ? "Showing overlay window" : "Hiding overlay window",
                exception);

            // Opacity is only mutated after a successful native sync. On failure
            // keep opacity and the cached requested state coherent with the
            // actual native visibility so the next request retries correctly.
            try
            {
                var nativeVisible = hasNativeVisibility
                    ? _overlayWindow.IsVisible
                    : _floatingWindow.IsVisible;
                _floatingWindow.Opacity = nativeVisible ? GetOverlayOpacity() : 0;
                _overlayWindowVisible = nativeVisible;
                SetNativePresentationVisible(_overlayMode && nativeVisible);
            }
            catch
            {
                _floatingWindow.Opacity = previousOpacity;
            }
        }
    }

    private double GetOverlayOpacity() =>
        !_overlayMode
            ? 1d
            : Math.Clamp(_model?.Settings.OverlayOpacityPercent ?? 100, 10, 100) / 100d;

    private void LogOverlayGameplayState(string visibilityPolicy, bool isPlaying, bool? isPaused)
    {
        var nativeVisible = OperatingSystem.IsWindows() || _macOverlay is not null
            ? _overlayWindow.IsVisible
            : _floatingWindow.IsVisible;
        AppLogger.Info(
            "Overlay gameplay state",
            $"visibilityPolicy={visibilityPolicy}; " +
            $"isPlaying={isPlaying}; paused={isPaused?.ToString() ?? "null"}; " +
            $"osuMinimized={_overlayWindow.IsMinimized}; " +
            $"requestedVisible={_overlayWindowVisible}; " +
            $"nativeVisible={nativeVisible}; opacity={_floatingWindow.Opacity:0.##}");
    }

    private string ResolveOverlayVisibilityPolicy()
    {
        if (_model is null)
        {
            return OverlayVisibilityPolicy.Always;
        }

        if (!string.IsNullOrWhiteSpace(_model.Settings.OverlayVisibilityPolicyOverride))
        {
            return OverlayVisibilityPolicy.Normalize(_model.Settings.OverlayVisibilityPolicyOverride);
        }

        var layout = OverlayPresentationService.ResolveLayout(_model.Settings);
        return OverlayVisibilityPolicy.Normalize(_presetCatalog.Get(layout).VisibilityPolicy);
    }

    private void SaveOverlayBounds()
    {
        if (!_overlayMode || _model is null)
        {
            return;
        }

        _model.Settings.OverlayX = _floatingWindow.Position.X;
        _model.Settings.OverlayY = _floatingWindow.Position.Y;
        _model.Settings.OverlayWidth = (int)Math.Ceiling(_floatingWindow.ClientSize.Width * OverlayDesktopScaling);
        _model.Settings.OverlayHeight = (int)Math.Ceiling(_floatingWindow.ClientSize.Height * OverlayDesktopScaling);
        _model.SaveSettings();
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new MessageDialog(title, message, L("button.yes"), L("button.no"));
        return await dialog.ShowDialog<bool>(this);
    }

    private async Task InfoAsync(string title, string message)
    {
        var dialog = new MessageDialog(title, message, L("button.ok"));
        await dialog.ShowDialog<bool>(this);
    }

}

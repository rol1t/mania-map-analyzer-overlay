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
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Etterna;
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
    private const string BaseUrl = "http://127.0.0.1:24050";
    private static readonly Uri _tosuBaseUri = new(BaseUrl);
    private static readonly TimeSpan _overlayFrameTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _documentLoadTimeout = TimeSpan.FromSeconds(15);

    private readonly OverlayPresetCatalog _presetCatalog = new();
    private readonly AnalyzerAdapterCatalog _analyzerCatalog = new();
    private readonly OverlayPresentationService _presentation;
    private readonly UpdateService _updates = new();
    private readonly WindowsOverlayController _windowsOverlay;
    private readonly SemaphoreSlim _presentationGate = new(1, 1);
    private readonly AnalyzerEngineCatalog _analyzerEngineCatalog = new();
    private readonly AnalyzerEnginePackageDeployer _analyzerEngineDeployer = new();
    private readonly EffectiveAnalysisConfigurationStore _effectiveAnalysisStore = new();
    private readonly TosuRealtimeRuntimeHost _overlayRealtimeHost;
    private readonly IOverlayWindow _overlayWindow;
    private readonly OverlayRuntimeCoordinator _runtimeCoordinator = new();
    private readonly OverlayPresentationDeliveryController _presentationDelivery;
    private readonly OverlaySurfaceLivenessMonitor _overlaySurfaceLiveness;
    private readonly OffscreenWebViewFrameObserver _offscreenFrameObserver;
    private readonly DispatcherTimer _overlaySurfaceWatchdogTimer;
    private static readonly JsonSerializerOptions _overlaySnapshotJsonOptions = new(JsonSerializerDefaults.Web);
    private NativeWebView Browser { get; set; } = null!;
    private long _browserNavigationGeneration;
    private CancellationTokenSource _documentLifetime = new();
    private bool _analysisDocumentLoaded;
    private MainViewModel? _model;
    private AnalyzerCoordinator? _analyzerCoordinator;
    private HeadlessAnalysisController? _headlessAnalysisController;
    private EtternaBeatmapSource? _etternaSource;
    private AnalyzerEngineSupervisorState? _lastSupervisorState;
    private AnalysisSnapshot? _lastAnalyzerSnapshot;
    private bool _initialized;
    private bool _overlayMode;
    private bool _overlayWidgetSized;
    private bool _overlayPlayStateKnown;
    private bool _overlayNativePlayStateKnown;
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
    private string _lastShadowRuntimeDiagnostic = string.Empty;
    private DateTimeOffset _lastShadowRuntimeDiagnosticAt;
    private string _lastShadowRuntimeMismatch = string.Empty;
    private DateTimeOffset _lastShadowRuntimeMismatchAt;
    private string _lastNativePauseCoachDiagnostic = string.Empty;
    private DateTimeOffset _lastNativePauseCoachDiagnosticAt;
    private string _lastNativePollBoundaryDiagnostic = string.Empty;
    private DateTimeOffset _lastNativePollBoundaryDiagnosticAt;
    private string _lastHeadlessPollHint = string.Empty;
    private bool _componentPreparationFailed;
    private bool _updatingLanguageSelector;
    private bool _isClosing;
    private readonly Dictionary<string, string> _lastGameplayTraceBySource = new(StringComparer.OrdinalIgnoreCase);
    private bool _overlayWindowVisible = true;
    private PixelPoint _normalPosition;
    private Size _normalClientSize;
    private NativeWebView? _headlessBrowser;
    private TaskCompletionSource<bool>? _headlessBrowserReady;
    private long _nextOverlayLayoutId;
    private long _activeOverlayLayoutId;
    private long _lastOverlayGeometrySequence;
    private Size? _overlayViewportLimit;
    private Size? _lastOverlayClientSize;

    internal DesktopStartupCheck? DesktopCheck
    {
        get; init;
    }

    internal bool OpenSourceSettings
    {
        get; init;
    }

    public MainWindow()
    {
        AppLogger.ErrorRaised += AppLogger_ErrorRaised;
        InitializeComponent();
        _widgetRecoveryTimer.Tick += WidgetRecoveryTimer_Tick;
        _overlaySurfaceLiveness = new OverlaySurfaceLivenessMonitor(
            _overlayFrameTimeout,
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
        _overlayRealtimeHost = new TosuRealtimeRuntimeHost(
            ReadNativeRealtimePayloadAsync,
            ApplyNativeRealtimeTelemetry,
            TimeSpan.FromMilliseconds(350),
            source: "native-http",
            logBoundary: reason => LogNativePollBoundary(reason),
            handleFailure: exception => AppLogger.Error("Polling tosu gameplay state", exception, userVisible: false));
        _runtimeCoordinator.TransitionApplied += ShadowRuntimeCoordinator_TransitionApplied;
        _runtimeCoordinator.ViewStateChanged += RuntimeCoordinator_ViewStateChanged;
        // The launcher is an ordinary opaque window. Keep its WebView2 on the
        // regular child-HWND path so the first document paint is not dependent
        // on the offscreen compositor being attached during Window.Opened.
        // Transparent overlay and headless surfaces opt into offscreen mode
        // explicitly below.
        Browser = CreateBrowser(new SolidColorBrush(Color.Parse("#0E1016")), offscreen: false);
        _presentation = new OverlayPresentationService(_presetCatalog, _analyzerCatalog,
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
        _windowsOverlay = new WindowsOverlayController(this);
        if (OperatingSystem.IsMacOS())
        {
            _macOverlay = new MacOverlayWindowController(this);
        }

        _overlayWindow = _macOverlay is not null ? _macOverlay : new WindowsOverlayWindowAdapter(_windowsOverlay);
        _windowsOverlay.ExitRequested += (_, _) => LeaveOverlayMode();
        _windowsOverlay.ClickThroughChanged += enabled => Browser.IsHitTestVisible = !enabled;
        _windowsOverlay.InteractionChanged += _ => UpdateOverlayVisibility();
        PositionChanged += (_, _) => UpdateOverlayViewport();
        ScalingChanged += (_, _) => UpdateOverlayViewport();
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
            PostShadowRuntimeEvent(sequence => new OsuWindowStateChanged(sequence, minimized));
            if (_overlayMode)
            {
                ApplyOverlayWindowAppearance(minimized);
                // Visibility is applied from the serialized runtime event.
                // Updating the HWND/publisher directly here could flush an
                // older frame before the minimized state reached the
                // coalescer, and used to race a second WebView InvokeScript.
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
        _isClosing = true;
        _documentLifetime.Cancel();
        _documentLifetime.Dispose();
        _ = ObserveControllerDisposeAsync(_folderSkinPresentation.DisposeAsync().AsTask());
        AppLogger.ErrorRaised -= AppLogger_ErrorRaised;
        _widgetRecoveryTimer.Stop();
        if (_trackerSession is { } tracker)
        {
            _trackerSession = null;
            _ = ObserveControllerDisposeAsync(tracker.DisposeAsync().AsTask());
        }
        _overlaySurfaceWatchdogTimer.Stop();
        _overlaySurfaceLiveness.Reset();
        _offscreenFrameObserver.Dispose();
        BeginNativePresentationSession();
        _overlayRealtimeHost.Dispose();
        if (_etternaSource is not null)
        {
            _ = ObserveControllerDisposeAsync(_etternaSource.DisposeAsync().AsTask());
        }

        if (OperatingSystem.IsMacOS())
        {
            ReleaseMacOverlay(windowIsOpen: false);
        }

        _windowsOverlay.Dispose();
        _updates.Dispose();
        if (_analyzerCoordinator is not null)
        {
            _analyzerCoordinator.SnapshotChanged -= AnalyzerSnapshotChanged;
        }

        if (_headlessAnalysisController is not null)
        {
            _headlessAnalysisController.StateChanged -= HeadlessAnalysisController_StateChanged;
            _headlessAnalysisController.ResultProduced -= HeadlessAnalysisController_ResultProduced;
            _headlessAnalysisController.AnalysisRequestStarted -= HeadlessAnalysisController_AnalysisRequestStarted;
            _headlessAnalysisController.AnalysisRequestFailed -= HeadlessAnalysisController_AnalysisRequestFailed;
            _headlessAnalysisController.BeatmapSourceStateChanged -= HeadlessAnalysisController_BeatmapSourceStateChanged;
            var disposeTask = _headlessAnalysisController.DisposeAsync().AsTask();
            _ = ObserveControllerDisposeAsync(disposeTask);
        }

        if (_headlessBrowser is not null)
        {
            _headlessBrowser.NavigationCompleted -= HeadlessBrowser_NavigationCompleted;
            HeadlessBrowserHost.Child = null;
            _headlessBrowser = null;
        }

        _model?.Dispose();
        _runtimeCoordinator.TransitionApplied -= ShadowRuntimeCoordinator_TransitionApplied;
        _runtimeCoordinator.ViewStateChanged -= RuntimeCoordinator_ViewStateChanged;
        _ = ObserveControllerDisposeAsync(_runtimeCoordinator.DisposeAsync().AsTask());
        base.OnClosed(e);
    }

    private NativeWebView CreateBrowser(IBrush background, bool offscreen)
    {
        var browser = new NativeWebView
        {
            Background = background,
            // Restoring keyboard focus on Windows activation can call MoveFocus on an invalid WebView2 controller.
            // The widget only needs pointer input, which is independent of keyboard focus.
            Focusable = !OperatingSystem.IsWindows()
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
        browser.WebMessageReceived += Browser_WebMessageReceived;
        browser.NewWindowRequested += Browser_NewWindowRequested;
        if (offscreen)
        {
            browser.AdapterCreated += (_, args) => OverlayBrowserAdapterCreated(browser, args);
        }
        return browser;
    }

    private NativeWebView CreateHeadlessBrowser()
    {
        var browser = new NativeWebView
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
        browser.NavigationCompleted += HeadlessBrowser_NavigationCompleted;
        HeadlessBrowserHost.Child = browser;
        return browser;
    }

    private void ReplaceBrowser(IBrush background, bool offscreen)
    {
        _overlaySurfaceLiveness.Reset();
        _offscreenFrameObserver.Detach();
        InvalidateBrowserNavigation();
        BeginNativePresentationSession();
        var previous = Browser;
        previous.NavigationStarted -= Browser_NavigationStarted;
        previous.NavigationCompleted -= Browser_NavigationCompleted;
        previous.AdapterDestroyed -= Browser_AdapterDestroyed;
        previous.WebMessageReceived -= Browser_WebMessageReceived;
        previous.NewWindowRequested -= Browser_NewWindowRequested;
        BrowserHost.Child = null;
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
        ReplaceBrowser(Brushes.Transparent, offscreen: !OperatingSystem.IsMacOS());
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

    private void RecoverFrozenOverlaySurface()
    {
        if (_isClosing ||
            !_overlayMode ||
            !_shadowPresentationReady ||
            !_shadowPresentationVisible ||
            !ReferenceEquals(BrowserHost.Child, Browser))
        {
            return;
        }

        var details = FormattableString.Invariant(
            $"No WebView frame or probe reply within {_overlayFrameTimeout.TotalSeconds}s. Skin={_model?.Settings.OverlayPresetId}, beatmap={DisplayedBeatmapId}.");
        ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.frozen") + Environment.NewLine + details);
    }

    private async void RequestOverlayFrame(long id)
    {
        try
        {
            await Browser.InvokeScript(FormattableString.Invariant($"window.__overlayHostRuntime?.probeFrame({id});"))
                .WaitAsync(_overlayFrameTimeout);
        }
        catch (Exception exception)
        {
            // A late compositor frame can still satisfy the probe before the monitor's deadline.
            AppLogger.Debug("Checking overlay responsiveness", exception.Message);
        }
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

    private async Task<JsonElement?> ReadNativeRealtimePayloadAsync(CancellationToken cancellationToken)
    {
        MainViewModel? model = _model;
        if (model is null)
        {
            return null;
        }

        if (_etternaSource?.ReadGameplay() is { } etterna)
        {
            return etterna;
        }

        TosuRealtimePayloadResult result = await model.Tosu
            .GetGameplayPayloadResultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            string status = result.StatusCode is { } code
                ? $"; status={(int)code}"
                : string.Empty;
            LogNativePollBoundary($"payload-{result.FailureKind}{status}", result.Detail);
            if (result.StatusCode == System.Net.HttpStatusCode.InternalServerError)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_etternaSource?.Current is null)
                    {
                        model.SetActiveGameClient(null);
                    }
                });
            }
        }

        return result.Payload;
    }

    private async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _model = DataContext as MainViewModel ?? throw new InvalidOperationException("Main view model is unavailable.");
        _useManiaTracker = TrackerSourceRequested;
        SettingsToggle.IsChecked = OpenSourceSettings;
        ManiaMapAnalyzerOverlay.UiText.Initialize(_model.Settings.Language);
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
        _model.Tosu.StateChanged += Tosu_StateChanged;
        _windowsOverlay.RegisterHotkeys();
        SetControlsEnabled(false);
        var preparationTitle = L("dialog.prepare.title");
        var preparationMessage = L("dialog.prepare.message");
        if (DesktopCheck is { } check)
        {
            if (OperatingSystem.IsMacOS() &&
                (!_useManiaTracker || SourceSelector.IsVisible || !FixedSourceLabel.IsVisible ||
                    FixedSourceLabel.Text != L("tracker.source")))
            {
                throw new InvalidOperationException("macOS must use ManiaTracker API with a fixed source label.");
            }

            if (CanConfigureTrackerKey && (!TrackerKeyButton.IsVisible || TrackerKeyButton.Content is not string label ||
                label != L("tracker.key_toolbar")))
            {
                throw new InvalidOperationException("The ManiaTracker API key button is unavailable.");
            }

            if (CanLaunchLazer && !Equals(RestartButton.Content, L("tracker.launch_lazer")))
            {
                throw new InvalidOperationException("The osu!lazer launch button is unavailable.");
            }

            await check.VerifyAsync(this, Browser, preparationTitle,
                () => ShowMessagePage(preparationTitle, preparationMessage, false),
                () =>
                {
                    _useManiaTracker = true;
                    _trackerFrame = DesktopStartupCheck.TrackerFixture;
                    NavigateCurrentAnalysis();
                }, async () =>
                {
                    if (!CustomWidgetSkins.IsEnabled)
                    {
                        await DesktopStartupCheck.VerifyBuiltInSkinMenuAsync(SkinSelector, Browser,
                            BuiltInSkinFolders.ResolveId(_model.Settings), DefaultSkin, RadarSkin, ManiaTrackerLikeSkin, LazerGraphiteSkin);
                        await DesktopStartupCheck.VerifyFolderSkinAsync(SkinSelector, Browser, ReloadFolderSkinOptions);
                    }
                    else if (OperatingSystem.IsWindows())
                    {
                        await check.VerifyCustomSkinMenuAsync(SkinSelector, CustomSkinOption);
                    }

                    if (check.VerifyLazerRating)
                    {
                        await VerifyLazerRatingAsync();
                    }
                    else if (OperatingSystem.IsMacOS())
                    {
                        await VerifyMacOverlayAsync();
                    }
                });
            return;
        }

        if (_useManiaTracker)
        {
            await StartTrackerModeAsync();
            var launcherUpdate = await _updates.CheckLauncherAsync();
            if (!_isClosing)
            {
                await OfferLauncherUpdateAsync(launcherUpdate);
            }
            return;
        }

        _analyzerCoordinator = new AnalyzerCoordinator(
            _analyzerCatalog.List().Select(package => package.Adapter),
            _model.Settings.AnalyzerProviderId);
        _analyzerCoordinator.SnapshotChanged += AnalyzerSnapshotChanged;
        ShowMessagePage(preparationTitle, preparationMessage, false);

        if (!await CheckUpdatesAsync())
        {
            return;
        }

        await _model.StartAsync();
        _overlayRealtimeHost.Attach(_model.Tosu);
        if (_model.Tosu.IsRunning)
        {
            SetComponentPreparationState(false);
            _model.SetStatus(
                L(_model.Tosu.Ownership == TosuInstanceOwnership.External
                    ? "status.tosu_connected_existing"
                    : "status.tosu_running"),
                true);
            SetControlsEnabled(true);
            NavigateCurrentAnalysis();
        }
        else
        {
            SetComponentPreparationState(true);
            SetControlsEnabled(false, keepRestart: true);
            ShowMessagePage(L("status.tosu_not_running"),
                _updates.SupportsManagedTosu ? _model.Status : L("update.warning_platform"), true);
        }

        await InitializeHeadlessAnalysisControllerAsync();
    }

    private async Task InitializeHeadlessAnalysisControllerAsync()
    {
        try
        {
            var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            _etternaSource = new EtternaBeatmapSource(new TosuBeatmapSource(httpClient, _tosuBaseUri)
            {
                PlayAccuracy = _overlayRealtimeHost.PlayAccuracy
            });
            _etternaSource.Start();
            var beatmapSource = _etternaSource;
            _headlessBrowser ??= CreateHeadlessBrowser();
            var scriptHostFactory = () => new WebViewAnalyzerScriptHost(() =>
                _headlessBrowser ?? throw new InvalidOperationException("The headless analyzer WebView is unavailable."));
            // Headless analysis has its own offscreen WebView. Presentation
            // navigation and overlay recreation therefore cannot reset the
            // analyzer runtime or deliver messages to a detached document.
            var presenter = new RuntimeAnalysisSnapshotPresenter(async (
                snapshot,
                requestId,
                configurationIdentity,
                cancellationToken) =>
            {
                OverlayRuntimeState current = _runtimeCoordinator.Current;
                // When the matching realtime transition is already queued but
                // not reduced yet, Current still belongs to the previous map.
                // An unconditional generation capture would make the correct
                // analysis event causally stale as soon as that preceding
                // realtime event advances the generation. Zero deliberately
                // delegates ordering to the beatmap identity in that case.
                long beatmapGeneration = OverlayRuntimeAnalysisCausality.ResolveBeatmapGeneration(
                    current,
                    snapshot);
                OverlayRuntimeState accepted = await _runtimeCoordinator.DispatchAsync(
                    sequence => new AnalysisSnapshotReceived(
                        sequence,
                        snapshot,
                        beatmapGeneration,
                        requestId,
                        configurationIdentity ?? string.Empty,
                        requestId is null
                            ? AnalysisSnapshotProducer.Unspecified
                            : AnalysisSnapshotProducer.Headless),
                    cancellationToken);
                if (!ReferenceEquals(accepted.LatestAnalysis, snapshot)
                    && !ReferenceEquals(accepted.AnalysisRequest?.Snapshot, snapshot))
                {
                    throw new InvalidOperationException(
                        $"Application runtime rejected analysis for beatmap '{snapshot.Beatmap.Id}'.");
                }
            });

            _headlessAnalysisController = new HeadlessAnalysisController(
                new HeadlessEngineServices(_analyzerEngineCatalog, _analyzerEngineDeployer, scriptHostFactory),
                httpClient,
                beatmapSource,
                presenter,
                _effectiveAnalysisStore,
                TimeSpan.FromMilliseconds(900));

            _headlessAnalysisController.StateChanged += HeadlessAnalysisController_StateChanged;
            _headlessAnalysisController.ResultProduced += HeadlessAnalysisController_ResultProduced;
            _headlessAnalysisController.AnalysisRequestStarted += HeadlessAnalysisController_AnalysisRequestStarted;
            _headlessAnalysisController.AnalysisRequestFailed += HeadlessAnalysisController_AnalysisRequestFailed;
            _headlessAnalysisController.BeatmapSourceStateChanged += HeadlessAnalysisController_BeatmapSourceStateChanged;

            // Ensure the WebView has finished loading the analysis page before
            // bootstrapping the headless runtime. Injecting the runtime too early
            // makes globalThis.location.href point at the previous document and
            // the subsequent navigation resets the bridge, producing engine.runtime_reset.
            await EnsureHeadlessBrowserReadyAsync();
            await _headlessAnalysisController.StartAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Initializing headless analysis controller", exception);
        }
    }

    private void Tosu_StateChanged(object? sender, TosuStateChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            PostShadowRuntimeEvent(sequence => new TosuConnectionChanged(
                sequence,
                e.State,
                e.TransportGeneration));
            StatusDot.Fill = new SolidColorBrush(Color.Parse(e.IsRunning ? "#3DCF8E" : "#FF5F7E"));
            if (e.IsRunning)
            {
                SetControlsEnabled(true);
                if (_headlessAnalysisController is not null)
                {
                    _ = _headlessAnalysisController.NotifyTosuRestartAsync();
                }
            }
            else
            {
                if (_etternaSource?.Current is null)
                {
                    _model?.SetActiveGameClient(null);
                }

                if (_initialized && _overlayMode)
                {
                    ReturnToLauncherAfterGameExit(
                        "status.osu_stopped");
                }
                else if (_initialized)
                {
                    SetControlsEnabled(false, keepRestart: true);
                }
            }
        });
    }

    private void ReturnToLauncherAfterGameExit(string statusKey)
    {
        if (!_overlayMode || _etternaSource?.Current is not null)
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

    private async Task EnsureHeadlessBrowserReadyAsync()
    {
        try
        {
            _headlessBrowser ??= CreateHeadlessBrowser();
            if (ActiveAnalyzer.MatchesAnalysisUri(_headlessBrowser.Source))
            {
                await Task.Delay(400);
                return;
            }

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _headlessBrowserReady = completion;
            try
            {
                _headlessBrowser.Navigate(new Uri(AnalysisUrl));

                var completed = await Task.WhenAny(completion.Task, Task.Delay(3000));
                if (completed == completion.Task)
                {
                    try
                    {
                        await completion.Task;
                    }
                    catch (Exception navigationException)
                    {
                        AppLogger.Warning("Waiting for analysis WebView", "WebView navigation task faulted before headless bootstrap.", navigationException);
                    }
                }

                // Give the DOM a moment to settle before injecting the runtime.
                await Task.Delay(400);
            }
            finally
            {
                if (ReferenceEquals(_headlessBrowserReady, completion))
                {
                    _headlessBrowserReady = null;
                }
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Waiting for analysis WebView", $"Could not confirm WebView readiness before bootstrapping headless engine: {exception.Message}", exception);
            await Task.Delay(800);
        }
    }

    private async void HeadlessBrowser_NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        try
        {
            if (!ReferenceEquals(sender, _headlessBrowser))
            {
                return;
            }

            if (e.IsSuccess && ActiveAnalyzer.MatchesAnalysisUri(_headlessBrowser.Source))
            {
                _headlessBrowserReady?.TrySetResult(true);
            }

            if (_headlessAnalysisController is null)
            {
                return;
            }

            var status = _headlessAnalysisController.CurrentState.Status;
            if (status is not (AnalyzerEngineSupervisorStatus.Ready
                or AnalyzerEngineSupervisorStatus.Fallback
                or AnalyzerEngineSupervisorStatus.Error))
            {
                return;
            }

            await _headlessAnalysisController.NotifyNavigationAsync();
            await _headlessAnalysisController.RepublishLastSnapshotAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Handling headless WebView navigation", exception, userVisible: false);
        }
    }

    private void HeadlessAnalysisController_StateChanged(object? sender, AnalyzerEngineSupervisorState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _lastSupervisorState = state;
            UpdateHeadlessStatusUi(state);
            if (state.IsFallback)
            {
                ReportWidgetFailure(L("widget_error.analyzer"), state.Message, restartAnalyzer: true);
            }
        });
    }

    private void HeadlessAnalysisController_AnalysisRequestStarted(
        object? sender,
        HeadlessAnalysisRequestStartedEventArgs e)
    {
        HeadlessAnalysisKey key = e.AnalysisKey;
        string beatmapId = key.BeatmapKey.BeatmapId;
        OverlayRuntimeState current = _runtimeCoordinator.Current;
        long generation = string.Equals(current.BeatmapId, beatmapId, StringComparison.Ordinal)
            ? current.BeatmapGeneration
            : 0;
        PostShadowRuntimeEvent(sequence => new AnalysisRequestStarted(
            sequence,
            e.RequestId,
            generation,
            beatmapId,
            HeadlessAnalysisKeyBuilder.BuildConfigurationIdentity(key)));
    }

    private void HeadlessAnalysisController_AnalysisRequestFailed(
        object? sender,
        HeadlessAnalysisRequestFailedEventArgs e)
    {
        HeadlessAnalysisKey key = e.AnalysisKey;
        string beatmapId = key.BeatmapKey.BeatmapId;
        OverlayRuntimeState current = _runtimeCoordinator.Current;
        long generation = string.Equals(current.BeatmapId, beatmapId, StringComparison.Ordinal)
            ? current.BeatmapGeneration
            : 0;
        PostShadowRuntimeEvent(sequence => new AnalysisRequestFailed(
            sequence,
            e.RequestId,
            e.FailureCode,
            e.FailureMessage,
            generation,
            beatmapId,
            HeadlessAnalysisKeyBuilder.BuildConfigurationIdentity(key)));
    }

    private void HeadlessAnalysisController_ResultProduced(object? sender, HeadlessAnalysisResultEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (e.Beatmap.EtternaDifficulty is not null)
            {
                _model?.SetActiveGameClient("etterna");
            }

            if (e.Outcome == AnalysisOutcome.Failed)
            {
                ReportWidgetFailure(L("widget_error.analyzer"),
                    e.Diagnostics.Count == 0 ? L("status.headless_failed") :
                        string.Join(Environment.NewLine, e.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")),
                    restartAnalyzer: e.Diagnostics.Any(AnalyzerDiagnosticClassifier.IsTransientEngineFailure));
            }

            var status = FormatHeadlessResultStatus(e);
            if (status is not null)
            {
                _model?.SetStatus(status);
            }
        });
    }

    private void HeadlessAnalysisController_BeatmapSourceStateChanged(object? sender, HeadlessBeatmapSourceStateEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var status = e.State switch
            {
                HeadlessBeatmapSourceState.OsuNotRunning => L("status.headless_osu_not_running"),
                HeadlessBeatmapSourceState.NoBeatmap => L("status.headless_no_beatmap"),
                HeadlessBeatmapSourceState.UnsupportedMode => L("status.headless_unsupported_mode"),
                _ => null
            };

            if (status is not null && _model is not null && !string.Equals(_model.Status, status, StringComparison.Ordinal))
            {
                _model.SetStatus(status);
            }
        });
    }

    private string? FormatHeadlessResultStatus(HeadlessAnalysisResultEventArgs e)
    {
        var diagnosticsSummary = e.Diagnostics.Count == 0
            ? string.Empty
            : $" {string.Join("; ", e.Diagnostics.Take(2).Select(diagnostic => diagnostic.Code))}";

        if (e.Outcome == AnalysisOutcome.Partial)
        {
            return L("status.headless_partial") + $" {e.ActualAlgorithm ?? e.Beatmap.Metadata.Version} partial" + diagnosticsSummary;
        }

        if (e.Outcome == AnalysisOutcome.Success)
        {
            var star = e.Snapshot.Difficulty.StarRating?.ToString() ?? "n/a";
            var algo = e.ActualAlgorithm ?? e.Beatmap.Metadata.Version;
            return L("status.headless_success") + $" {e.Beatmap.Metadata.Title} [{e.Beatmap.Metadata.Version}] {algo} star={star}";
        }

        if (e.Outcome == AnalysisOutcome.Failed)
        {
            return L("status.headless_failed") + diagnosticsSummary + " (DOM fallback)";
        }

        return null;
    }

    private void UpdateHeadlessStatusUi(AnalyzerEngineSupervisorState state)
    {
        if (_model is null)
        {
            return;
        }

        var prefix = state.IsReady ? "[Headless Ready] " :
                     state.IsFallback ? "[DOM Fallback] " :
                     "[Headless] ";
        var diagnosticsSummary = state.Diagnostics.Count == 0
            ? string.Empty
            : $" Diagnostics: {string.Join(", ", state.Diagnostics.Take(3).Select(diagnostic => diagnostic.Code))}";
        var statusMessage = state.Status switch
        {
            AnalyzerEngineSupervisorStatus.Ready => UiText.Format("status.headless_ready", state.EngineId ?? "unknown"),
            AnalyzerEngineSupervisorStatus.Fallback => UiText.Format("status.headless_fallback", state.Message) + diagnosticsSummary,
            AnalyzerEngineSupervisorStatus.ProbeFailed => UiText.Format("status.headless_probe_failed", state.Message),
            AnalyzerEngineSupervisorStatus.Error => UiText.Format("status.headless_error", state.Message),
            _ => prefix + state.Message + diagnosticsSummary
        };

        AppLogger.Info("Analyzer engine supervisor state", $"{state.Status} engine={state.EngineId ?? "none"} fallback={state.IsFallback} message={state.Message}");

        if (state.IsReady || state.IsFallback)
        {
            _model.SetStatus(statusMessage);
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

    private async Task<bool> CheckUpdatesAsync()
    {
        if (_model is null)
        {
            return false;
        }

        _model.SetStatus(L("status.checking_updates"));
        try
        {
            var progress = new Progress<UpdateProgress>(update =>
                _model.SetStatus(LocalizeUpdateMessage(update.Message)));
            var result = await _updates.CheckComponentsAsync(progress: progress);
            if (!result.Success)
            {
                throw new InvalidOperationException(result.Error ?? L("status.update_failed"));
            }

            if (await OfferLauncherUpdateAsync(result))
            {
                return false;
            }
            if (result.UpdatedTosu || result.UpdatedAddon)
            {
                _model.SetStatus(L("status.components_updated"));
            }
            else if (string.Equals(result.Compatibility, "unsupported", StringComparison.OrdinalIgnoreCase))
            {
                await InfoAsync(L("dialog.compatibility.title"), UiText.Format("dialog.compatibility.message", result.LazerVersion));
            }

            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                _model.SetStatus(LocalizeResourceOrText(result.Warning));
            }

            SetComponentPreparationState(false);
            return true;
        }
        catch (Exception exception)
        {
            SetComponentPreparationState(true);
            var title = L("dialog.components_error.title");
            var retry = L("dialog.components_error.message");
            var details = exception.Message.Trim();
            _model.SetStatus(title);
            SetControlsEnabled(false, keepRestart: true);
            ShowMessagePage(title, string.IsNullOrWhiteSpace(details) ? retry : retry + "\n\n" + details, true);
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.WriteAllText(Path.Combine(AppPaths.DataDirectory, "startup-update-error.log"),
                    DateTime.Now + Environment.NewLine + exception);
            }
            catch (Exception logException)
            {
                AppLogger.Warning("Writing startup update error details", "Could not persist the startup error details.", logException);
            }
            return false;
        }
    }

    private void SetComponentPreparationState(bool failed)
    {
        _componentPreparationFailed = failed;
        RestartButton.Content = _useManiaTracker ? L(CanLaunchLazer ? "tracker.launch_lazer" : "tracker.reconnect") : failed
            ? L("status.retry_preparation")
            : L("status.restart");
    }

    private string LocalizeUpdateMessage(string message)
    {
        if (message.StartsWith("status.", StringComparison.Ordinal))
        {
            var separator = message.IndexOf('|');
            return separator > 0
                ? UiText.Format(message[..separator], message[(separator + 1)..])
                : L(message);
        }
        return message switch
        {
            "Checking component releases…" => L("status.update_checking"),
            "Downloading tosu…" => L("status.update_tosu_download"),
            "Downloading ManiaMapAnalyser…" => L("status.update_analyser_download"),
            "Components are ready." => L("status.update_ready"),
            "Components are up to date." => L("status.update_current"),
            "Component preparation failed." => L("status.update_failed"),
            _ when message.StartsWith("Downloading tosu ", StringComparison.Ordinal) => L("status.update_tosu_download"),
            _ when message.StartsWith("Downloading ManiaMapAnalyser ", StringComparison.Ordinal) => L("status.update_analyser_download"),
            _ => message
        };
    }

    private void ApplyLanguage()
    {
        if (_model is null)
        {
            return;
        }

        Title = L("window.title");
        BrandText.Text = L("app.brand");
        _model.RefreshActiveGameClientLabel();
        SkinLabel.Text = L("launcher.skin");
        SettingsToggle.Content = L("launcher.settings");
        SourceLabel.Text = L("launcher.data_source");
        SourceChangeHint.Text = L("tracker.source_change_hint");
        LanguageLabel.Text = L("button.language");
        SkinFilesLabel.Text = L("launcher.skin_files");
        PreviewLabel.Text = L("launcher.preview");
        DefaultName.Text = L("launcher.skin_default");
        DefaultDescription.Text = L("launcher.default_description");
        RadarName.Text = L("launcher.skin_radar");
        RadarDescription.Text = L("launcher.radar_description");
        TrackerSkinName.Text = L("launcher.skin_mania_tracker_like");
        TrackerSkinDescription.Text = L("launcher.tracker_description");
        GraphiteDescription.Text = L("launcher.graphite_description");
        CustomSkinOption.Content = L("custom_skin.menu");
        OpenSkinsFolderButton.Content = L("folder_skin.open");
        OpenBuiltInSkinsButton.Content = L("folder_skin.originals");
        RefreshSkinsButton.Content = L("folder_skin.refresh");
        OverlayButton.Content = L("launcher.open_overlay");
        MacOverlayDragLabel.Text = L("overlay.mac.drag");
        MacOverlayLockButton.Content = L("overlay.mac.lock");
        MacOverlayExitButton.Content = L("overlay.mac.back");
        ApplyTrackerSourceLabels();
        CopyPngButton.Content = L("widget_png.button");
        ExportLogButton.Content = L("log.export");
        CopyErrorButton.Content = L("widget_error.copy");
        ExportLogButton.IsEnabled = StorageProvider.CanSave;
        RefreshWidgetPngButton();
        SetComponentPreparationState(_componentPreparationFailed);
        RefreshLanguageSelector();
    }

    private string LocalizeResourceOrText(string value)
    {
        return value.StartsWith("update.", StringComparison.Ordinal)
            ? L(value)
            : value;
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

    private AnalyzerAdapterPackage ActiveAnalyzer =>
        _presentation.ResolveAnalyzer(_model?.Settings.AnalyzerProviderId);

    private string AnalysisUrl => ActiveAnalyzer.GetAnalysisUri(_tosuBaseUri).ToString();

    private void SetControlsEnabled(bool enabled, bool keepRestart = false)
    {
        OverlayButton.IsEnabled = enabled;
        RestartButton.IsEnabled = enabled || keepRestart;
    }

    private void Navigate(string url)
    {
        try
        {
            var destination = new Uri(url);
            _analysisNavigationRequested = ActiveAnalyzer.MatchesAnalysisUri(destination);
            // A navigation/reinjection invalidates any call targeting the
            // previous document. Keep the latest native snapshot so the new
            // document can replay it after NavigationCompleted in either
            // launcher-preview or overlay mode.
            InvalidateBrowserNavigation();

            Browser.Navigate(destination);
        }
        catch (Exception exception)
        {
            ReportWidgetFailure(L("widget_error.runtime"), exception.ToString());
        }
    }

    private void ShowMessagePage(string title, string message, bool error)
    {
        var accent = error ? "#ff5f7e" : "#8a7dff";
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
            Browser.NavigateToString(html, new Uri(BaseUrl));
        }
        catch (Exception exception)
        {
            AppLogger.Error("Showing error page", exception, userVisible: false);
        }
    }

    private void Browser_NavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        // WebKit reports navigation of the embedded skin iframe through this event too.
        if (!_isClosing && !e.Cancel && ReferenceEquals(sender, Browser) && !_folderSkinPresentation.IsSkinFrame(e.Request))
        {
            InvalidateBrowserNavigation();
        }
    }

    private async void Browser_NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (_isClosing || !ReferenceEquals(sender, Browser) || !_analysisNavigationRequested || _folderSkinPresentation.IsSkinFrame(e.Request))
        {
            return;
        }
        var lifetime = _documentLifetime.Token;
        try
        {
            var browser = Browser;
            if (!e.IsSuccess)
            {
                if (_useManiaTracker || ActiveAnalyzer.MatchesAnalysisUri(e.Request ?? browser.Source))
                {
                    ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
                }
                return;
            }

            var analysisDocumentReady = _useManiaTracker
                ? await IsTrackerDocumentAsync(browser).WaitAsync(lifetime)
                : ActiveAnalyzer.MatchesAnalysisUri(e.Request ?? browser.Source);
            if (DesktopCheck is not null)
            {
                AppLogger.Info("Checking preview navigation", $"Adapter={browser.AdapterInfo}; tracker={_useManiaTracker}; documentReady={analysisDocumentReady}; superseded={lifetime.IsCancellationRequested}.");
            }
            if (!analysisDocumentReady || lifetime.IsCancellationRequested)
            {
                return;
            }

            _analysisDocumentLoaded = true;
            var applied = await ApplyPresentationAsync(_model?.Settings ?? new LauncherSettings(), _overlayMode, lifetime);
            if (applied && !lifetime.IsCancellationRequested)
            {
                // An overlay HWND can be hidden while its document remains loaded.
                SetNativePresentationVisible(
                    _overlayMode ? _overlayWindowVisible && Opacity > 0 : IsVisible);
            }
        }
        catch (Exception) when (lifetime.IsCancellationRequested)
        {
            // The next document owns readiness and recovery.
        }
        catch (Exception exception)
        {
            ReportWidgetFailure(L("widget_error.runtime"), exception.ToString());
        }
    }

    private void Browser_NewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e) => e.Handled = true;

    private void Browser_WebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (!ReferenceEquals(sender, Browser))
        {
            return;
        }

        try
        {
            HandleBrowserWebMessage(e);
        }
        catch (Exception exception) { ReportWidgetFailure(L("widget_error.runtime"), exception.ToString()); }
    }

    private void HandleBrowserWebMessage(WebMessageReceivedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Body))
        {
            return;
        }

        var message = e.Body;

        const string framePrefix = "overlay:frame:";
        if (message.StartsWith(framePrefix, StringComparison.Ordinal) &&
            long.TryParse(message.AsSpan(framePrefix.Length), out var probe))
        {
            _overlaySurfaceLiveness.ObserveProbeReply(probe);
            return;
        }

        if (string.Equals(message, "overlay:native-drag", StringComparison.Ordinal))
        {
            HandleNativeOverlayDrag();
            return;
        }

        if (message.StartsWith(AnalyzerEngineScriptBridge.NativeMessagePrefix, StringComparison.Ordinal))
        {
            // WebViewAnalyzerScriptHost already subscribes to Browser.WebMessageReceived and forwards
            // this message to the bridge. Logging here is sufficient and avoids duplicate delivery.
            if (_headlessAnalysisController is not null && !_headlessAnalysisController.CurrentState.IsReady)
            {
                AppLogger.Info("Analyzer engine bridge", $"Received bridge message while supervisor state={_headlessAnalysisController.CurrentState.Status}.");
            }

            return;
        }

        if (message.StartsWith("overlay:error:", StringComparison.Ordinal))
        {
            ReportWidgetFailure(L("widget_error.runtime"), Uri.UnescapeDataString(message[14..]));
            return;
        }
        if (TryHandleGameplayStateTrace(message))
        {
            return;
        }
        if (TryHandlePauseCoachTrace(message))
        {
            return;
        }

        if (TryHandleAnalyzerMessage(message))
        {
            return;
        }

        if (string.Equals(message, "overlay:bridge-self-test", StringComparison.Ordinal))
        {
            AppLogger.Info("Overlay bridge self-test", "Received overlay bridge self-test message.");
            return;
        }

        if (!_overlayMode)
        {
            return;
        }

        if (message == "overlay:play:1")
        {
            if (!_overlayNativePlayStateKnown)
            {
                SetOverlaySuppressedByPlay(true, _overlayIsPaused);
            }

            return;
        }
        if (message == "overlay:play:0")
        {
            if (!_overlayNativePlayStateKnown)
            {
                SetOverlaySuppressedByPlay(false, false);
            }

            return;
        }
        if (message == "overlay:pause:1")
        {
            if (!_overlayNativePlayStateKnown && _overlayPlayStateKnown)
            {
                SetOverlaySuppressedByPlay(_overlayIsPlaying, true);
            }

            return;
        }
        if (message == "overlay:pause:0")
        {
            if (!_overlayNativePlayStateKnown && _overlayPlayStateKnown)
            {
                SetOverlaySuppressedByPlay(_overlayIsPlaying, false);
            }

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
        if (_macOverlay is not null || Volatile.Read(ref _overlayNativeDragPending) != 0 ||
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

    private bool TryHandleGameplayStateTrace(string message)
    {
        const string prefix = "overlay:state-debug:";
        if (!message.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var payload = Uri.UnescapeDataString(message[prefix.Length..]);
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var source = root.TryGetProperty("source", out var sourceElement) &&
                         sourceElement.ValueKind == JsonValueKind.String
                ? sourceElement.GetString() ?? "browser"
                : "browser";
            var name = root.TryGetProperty("name", out var nameElement) &&
                       nameElement.ValueKind == JsonValueKind.String
                ? nameElement.GetString() ?? string.Empty
                : string.Empty;
            int? number = root.TryGetProperty("number", out var numberElement) &&
                          numberElement.TryGetInt32(out var parsedNumber)
                ? parsedNumber
                : null;
            bool? isPlaying = root.TryGetProperty("isPlaying", out var playingElement) &&
                              playingElement.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? playingElement.GetBoolean()
                : null;
            bool? isPaused = root.TryGetProperty("isPaused", out var pausedElement) &&
                             pausedElement.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? pausedElement.GetBoolean()
                : null;
            bool? isFocused = root.TryGetProperty("focused", out var focusedElement) &&
                              focusedElement.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? focusedElement.GetBoolean()
                : null;
            TraceGameplayState(source, name, number, isPlaying, isPaused, isFocused);
        }
        catch (Exception exception)
        {
            AppLogger.Error("Reading gameplay state trace", exception, userVisible: false);
        }

        return true;
    }

    private void InvalidateBrowserNavigation()
    {
        Interlocked.Increment(ref _browserNavigationGeneration);
        var previous = _documentLifetime;
        _documentLifetime = new CancellationTokenSource();
        _analysisDocumentLoaded = false;
        _activeOverlayLayoutId = 0;
        _overlayViewportLimit = null;
        SetNativeBrowserReady(false);
        DiscardDocumentRecovery();
        previous.Cancel();
        previous.Dispose();
        if (_analysisNavigationRequested && !_isClosing)
        {
            _ = CheckDocumentReadyAsync(_documentLifetime.Token);
        }
    }

    private async Task CheckDocumentReadyAsync(CancellationToken lifetime)
    {
        try
        {
            await Task.Delay(_documentLoadTimeout, lifetime);
            if (!lifetime.IsCancellationRequested && !_shadowPresentationReady && CanRecoverWidget())
            {
                ReportWidgetFailure(L("widget_error.runtime"), L("widget_error.navigation_failed"), onlyWhileLoading: true);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
    }

    private static bool TryHandlePauseCoachTrace(string message)
    {
        const string adapterPrefix = "overlay:pause-coach-debug:";
        const string renderPrefix = "overlay:pause-coach-render-debug:";
        string? sourcePrefix = message.StartsWith(adapterPrefix, StringComparison.Ordinal)
            ? adapterPrefix
            : message.StartsWith(renderPrefix, StringComparison.Ordinal)
                ? renderPrefix
                : null;
        if (sourcePrefix is null)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(Uri.UnescapeDataString(message[sourcePrefix.Length..]));
            var root = document.RootElement;
            string GetString(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
            string GetNumber(string name) => root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Number or JsonValueKind.String
                ? value.ToString()
                : "null";
            string GetBool(string name) => root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean().ToString()
                : "null";

            AppLogger.Info(
                sourcePrefix == adapterPrefix ? "PauseCoach adapter telemetry" : "PauseCoach renderer telemetry",
                $"source={GetString("source")}; rawState={GetString("rawState")}; rawStateNumber={GetNumber("rawStateNumber")}; " +
                $"rawPaused={GetBool("rawPaused")}; normalizedIsPlaying={GetBool("normalizedIsPlaying")}; " +
                $"normalizedIsPaused={GetBool("normalizedIsPaused")}; runtimeState={GetString("runtimeState")}; " +
                $"beatmap={GetString("beatmapId")}; mapTimeMs={GetNumber("mapTimeMs")}; score={GetNumber("score")}; " +
                $"accuracy={GetNumber("accuracy")}; judgementCount={GetNumber("judgementCount")}; " +
                $"hitErrorArrayLength={GetNumber("hitErrorArrayLength")}; sessionId={GetString("sessionId")}; " +
                $"coachState={GetString("coachState")}");
        }
        catch (Exception exception)
        {
            AppLogger.Error("Reading Pause Coach trace", exception, userVisible: false);
        }

        return true;
    }

    private void TraceGameplayState(
        string source,
        string name,
        int? number,
        bool? isPlaying,
        bool? isPaused,
        bool? isFocused)
    {
        if (!_overlayMode)
        {
            return;
        }

        var signature = string.Join(
            '|',
            name,
            number?.ToString(CultureInfo.InvariantCulture) ?? "null",
            isPlaying?.ToString() ?? "null",
            isPaused?.ToString() ?? "null",
            isFocused?.ToString() ?? "null");
        if (_lastGameplayTraceBySource.TryGetValue(source, out var previousSignature) &&
            string.Equals(previousSignature, signature, StringComparison.Ordinal))
        {
            return;
        }

        _lastGameplayTraceBySource[source] = signature;
        AppLogger.Info(
            "Gameplay state trace",
            $"source={source}; name={name}; number={number?.ToString(CultureInfo.InvariantCulture) ?? "null"}; " +
            $"isPlaying={isPlaying?.ToString() ?? "null"}; paused={isPaused?.ToString() ?? "null"}; " +
            $"focused={isFocused?.ToString() ?? "null"}; " +
            $"nativeAuthoritative={_overlayNativePlayStateKnown}; widgetSized={_overlayWidgetSized}; opacity={Opacity:0.##}");
    }

    private bool TryHandleAnalyzerMessage(string message)
    {
        const string prefix = "analysis:";
        if (!message.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var payload = message[prefix.Length..];
        var separator = payload.IndexOf(':');
        if (separator <= 0 || separator == payload.Length - 1)
        {
            AppLogger.Error(
                "Handling analyzer message",
                new InvalidDataException("The analyzer bridge sent a malformed analysis message."));
            return true;
        }

        var adapterId = payload[..separator];
        var json = payload[(separator + 1)..];
        _analyzerCoordinator?.TryAccept(adapterId, json, out _);
        return true;
    }

    private void AnalyzerSnapshotChanged(AnalysisSnapshot snapshot)
    {
        // The presentation adapter is intentionally a fallback. Once the
        // headless analyzer is active it can emit incomplete DOM snapshots
        // for an old selection; those must not replace the headless result in
        // the authoritative runtime reducer.
        if (_headlessAnalysisController is { IsHeadlessActive: true })
        {
            return;
        }

        OverlayRuntimeState current = _runtimeCoordinator.Current;
        long beatmapGeneration = OverlayRuntimeAnalysisCausality.ResolveBeatmapGeneration(
            current,
            snapshot);
        PostShadowRuntimeEvent(sequence => new AnalysisSnapshotReceived(
            sequence,
            snapshot,
            beatmapGeneration,
            Producer: AnalysisSnapshotProducer.BrowserFallback));
        _lastAnalyzerSnapshot = snapshot;
        if (!_overlayMode || _overlayNativePlayStateKnown || snapshot.Gameplay.IsPlaying is not bool isPlaying)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayMode)
            {
                SetOverlaySuppressedByPlay(isPlaying, snapshot.Gameplay.IsPaused);
            }
        });
    }

    private async Task ApplyPresentationAsync()
    {
        if (_model is null || !_analysisDocumentLoaded || _isClosing)
        {
            return;
        }

        await ApplyPresentationAsync(_model.Settings, _overlayMode, _documentLifetime.Token);
    }

    private async Task<bool> ApplyPresentationAsync(
        LauncherSettings settings,
        bool presentationOverlayMode,
        CancellationToken cancellationToken)
    {
        var entered = false;
        var applied = false;
        try
        {
            await _presentationGate.WaitAsync(cancellationToken);
            entered = true;
            cancellationToken.ThrowIfCancellationRequested();
            SetNativeBrowserReady(false);
            var browser = Browser;
            var navigation = Volatile.Read(ref _browserNavigationGeneration);
            var layoutId = presentationOverlayMode ? ++_nextOverlayLayoutId : 0;
            Size? limit = presentationOverlayMode
                ? OverlaySizingModel.ViewportLimit(GetOverlayWorkArea(), OverlayDesktopScaling, OverlayToolbarHeight)
                : null;
            var scripts = await _folderSkinPresentation.BuildAsync(settings, presentationOverlayMode, layoutId, limit, _useManiaTracker, cancellationToken);
            if (scripts is null || _isClosing || !ReferenceEquals(browser, Browser) || navigation != Volatile.Read(ref _browserNavigationGeneration))
            {
                return false;
            }
            await browser.InvokeScript(scripts.SetupScript).WaitAsync(_documentLoadTimeout, cancellationToken);
            if (!ReferenceEquals(browser, Browser) || navigation != Volatile.Read(ref _browserNavigationGeneration))
            {
                return false;
            }

            _activeOverlayLayoutId = layoutId;
            _lastOverlayGeometrySequence = 0;
            _overlayViewportLimit = limit;
            await browser.InvokeScript(scripts.ObserverScript).WaitAsync(_documentLoadTimeout, cancellationToken);
            if (!ReferenceEquals(browser, Browser) || navigation != Volatile.Read(ref _browserNavigationGeneration))
            {
                return false;
            }
            try
            {
                var bridgeCapability = await browser.InvokeScript(
                    "JSON.stringify({chrome:typeof chrome !== 'undefined',webview:typeof chrome !== 'undefined' && !!chrome.webview,postMessage:typeof chrome !== 'undefined' && !!chrome.webview && typeof chrome.webview.postMessage === 'function',hostRuntime:!!window.__overlayHostRuntime,hostSend:typeof window.__overlayHostSend === 'function',resizeHandles:document.querySelectorAll('.overlay-resize-handle').length,pointerEvents:typeof window.PointerEvent === 'function'})").WaitAsync(_overlayFrameTimeout, cancellationToken);
                AppLogger.Debug(
                    "Overlay bridge capability",
                    bridgeCapability ?? "The WebView returned no bridge capability.");
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                AppLogger.Warning("Probing overlay bridge capability", exception.Message, exception);
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await browser.InvokeScript(
                    "if (typeof chrome !== 'undefined' && chrome.webview && typeof chrome.webview.postMessage === 'function') { chrome.webview.postMessage('overlay:bridge-self-test'); }").WaitAsync(_overlayFrameTimeout, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                AppLogger.Warning("Invoking overlay bridge self-test", exception.Message, exception);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_useManiaTracker && _trackerFrame is { } tracker)
            {
                SubmitTrackerView(tracker);
            }
            else if (presentationOverlayMode && _overlayMode)
            {
                // Setup can replace presentation markup without navigating.
                // Replay the current versioned state through the same
                // serialized desktop publisher instead of invoking a second,
                // competing appearance script on the WebView.
                _presentationDelivery.SubmitDesktop(
                    _runtimeCoordinator.CurrentViewState);
            }
            DiscardDocumentRecovery(onlyLoadingFailures: true);
            SetNativeBrowserReady(true);
            applied = true;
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
            if (entered)
            {
                _presentationGate.Release();
            }
        }

        return applied;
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
        Background = background;
        BrowserHost.Background = background;
        Browser.Background = background;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Opacity = _overlayWindowVisible ? GetOverlayOpacity() : 0;

        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayMode && _overlayWindow.IsMinimized == osuMinimized)
            {
                try
                {
                    _windowsOverlay.ReapplyNativeState(_overlayWindowVisible);
                    BrowserHost.InvalidateVisual();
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
        try
        {
            if (CanLaunchLazer)
            {
                await LaunchLazerAsync(model);
            }
            else if (_useManiaTracker)
            {
                await StartTrackerModeAsync();
            }
            else
            {
                await RestartComponentsAsync(model);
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

    private async Task RestartComponentsAsync(MainViewModel model)
    {
        SetComponentPreparationState(_componentPreparationFailed);
        SetControlsEnabled(false);
        ShowMessagePage(L("dialog.prepare_tosu.title"), L("dialog.prepare_tosu.message"), false);
        if (!await CheckUpdatesAsync())
        {
            return;
        }

        await model.RestartAsync();
        var running = model.Tosu.IsRunning;
        if (running)
        {
            SetComponentPreparationState(false);
            model.SetStatus(L("status.tosu_running"), true);
        }
        else
        {
            SetComponentPreparationState(true);
            ShowMessagePage(L("status.tosu_not_running"),
                L(_updates.SupportsManagedTosu ? "dialog.components_error.message" : "update.warning_platform"), true);
        }
        SetControlsEnabled(running, keepRestart: !running);
        if (running && _headlessAnalysisController is not null)
        {
            NavigateCurrentAnalysis();
            await EnsureHeadlessBrowserReadyAsync();
            await _headlessAnalysisController.RestartAsync();
        }

        if (!running && _headlessAnalysisController is not null)
        {
            await _headlessAnalysisController.NotifyTosuRestartAsync();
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
        if (_useManiaTracker)
        {
            UpdateTrackerStatus(_trackerFrame);
            NavigateCurrentAnalysis();
            return;
        }

        _model.SetStatus(L(_model.Tosu.IsRunning ? "status.tosu_running" : "status.tosu_not_running"), _model.Tosu.IsRunning);
        if (ActiveAnalyzer.MatchesAnalysisUri(Browser.Source))
        {
            InvalidateBrowserNavigation();
            Browser.Refresh();
        }
    }

    private async void Overlay_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await EnterOverlayModeAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Entering overlay mode", exception);
            if (_macOverlay is not null && _overlayMode)
            {
                LeaveOverlayMode();
            }
        }
    }

    private async Task EnterOverlayModeAsync()
    {
        if (_model is null || _overlayMode)
        {
            return;
        }

        if (OperatingSystem.IsWindows() && !_windowsOverlay.RegisterHotkeys())
        {
            await InfoAsync(L("dialog.hotkey.title"), L("dialog.hotkey.message"));
            return;
        }
        if (_model.Settings.OverlayHintVersion < 3 && DesktopCheck is null)
        {
            await InfoAsync(L("dialog.overlay.title"), L(_macOverlay is not null ? "overlay.mac.hint" : "dialog.overlay.message"));
            _model.Settings.OverlayHintVersion = 3;
            _model.SaveSettings();
        }

        _normalPosition = Position;
        _normalClientSize = ClientSize;
        _overlayMode = true;
        _overlayWidgetSized = false;
        _overlayPlayStateKnown = false;
        _overlayNativePlayStateKnown = false;
        _lastGameplayTraceBySource.Clear();
        _overlayIsPlaying = false;
        _overlayIsPaused = null;
        // The native collector is presentation-independent and has already
        // accumulated the current attempt in launcher preview. Keep that
        // session across the WebView swap so opening the overlay does not
        // briefly replace a complete window with a one-sample session.
        _lastNativePauseCoachDiagnostic = string.Empty;
        _lastNativePauseCoachDiagnosticAt = default;
        _lastNativePollBoundaryDiagnostic = string.Empty;
        _lastNativePollBoundaryDiagnosticAt = default;
        _overlaySuppressedByPolicy = false;
        _overlayVisibilityPolicy = ResolveOverlayVisibilityPolicy();
        PostShadowRuntimeEvent(sequence => new VisibilityPolicyChanged(sequence, _overlayVisibilityPolicy));
        PostShadowRuntimeEvent(sequence => new OverlayModeChanged(sequence, true));
        Opacity = 1;
        Toolbar.IsVisible = false;
        RootGrid.RowDefinitions[0].Height = new GridLength(OverlayToolbarHeight);
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        // The normal launcher has a much larger minimum size. In overlay
        // editing mode keep the widget's programmatic size range independent
        // of that launcher constraint.
        MinWidth = 120;
        MinHeight = 80;
        Topmost = true;
        // Keep Avalonia from permanently forcing WS_EX_TOOLWINDOW. The native
        // controller adds that style while osu! is protected and removes it in
        // the safe edit state, where an activatable/task-switchable HWND is
        // required for reliable WebView2 pointer input.
        ShowInTaskbar = true;
        RecreateOverlayBrowser();
        ApplyOverlayWindowAppearance(_overlayWindow.IsMinimized);

        var scale = Math.Clamp(_model.Settings.OverlayScalePercent, 50, 180) / 100d;
        var baseSize = _folderSkinPresentation.InitialSize;
        PixelPoint? savedPosition = _model.Settings.OverlayX > -30000 && _model.Settings.OverlayY > -30000
            ? new PixelPoint(_model.Settings.OverlayX, _model.Settings.OverlayY)
            : null;
        var savedScreen = savedPosition is { } saved ? Screens.ScreenFromPoint(saved) : null;
        var workArea = savedScreen?.WorkingArea ?? GetOverlayWorkArea();
        var dpiScale = _macOverlay is not null ? DesktopScaling : savedScreen?.Scaling ?? RenderScaling;
        var initialCardSize = OverlaySizingModel.FitSize(
            new Size(baseSize.Width * scale, baseSize.Height * scale),
            OverlaySizingModel.ViewportLimit(workArea, dpiScale, OverlayToolbarHeight));
        var initialSize = new Size(initialCardSize.Width, initialCardSize.Height + OverlayToolbarHeight);
        ClientSize = initialSize;
        _lastOverlayClientSize = initialSize;
        var initialPosition = savedPosition ??
            new PixelPoint(workArea.Right - (int)Math.Ceiling(initialSize.Width * dpiScale) - 18, workArea.Y + 18);
        Position = OverlaySizingModel.FitPosition(initialPosition, initialSize, initialSize, workArea, dpiScale);
        // Keep the native HWND alive while applying Avalonia chrome/size changes
        // that may recreate it. Synchronize visibility and native state only on
        // the final handle so a hidden window is not lost during recreation.
        if (OperatingSystem.IsMacOS())
        {
            EnterMacOverlay();
        }
        else
        {
            _windowsOverlay.Enter();
            _windowsOverlay.ReapplyNativeState(visible: true);
        }
        UpdateOverlayVisibility();
        BrowserHost.Child = Browser;
        NavigateCurrentAnalysis();
        if (_useManiaTracker && _trackerFrame is { } tracker)
        {
            ApplyTrackerGameplay(tracker);
        }
    }

    private void LeaveOverlayMode()
    {
        if (!_overlayMode || _model is null || _isClosing)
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
        // Mark the Avalonia side as launcher mode before native teardown so
        // controller callbacks from clearing minimized/focus state cannot
        // re-enter overlay visibility or transparency logic.
        _overlayMode = false;
        _lastOverlayClientSize = null;
        // Release the native click-through/disabled state before detaching the
        // overlay WebView. Detaching a protected child HWND can otherwise leave
        // the restored launcher top-level HWND disabled until the next native
        // state transition.
        if (OperatingSystem.IsMacOS())
        {
            ReleaseMacOverlay(windowIsOpen: true);
        }
        else
        {
            _windowsOverlay.Leave();
        }
        Browser.IsHitTestVisible = true;
        BrowserHost.IsHitTestVisible = true;
        var launcherBackground = new SolidColorBrush(Color.Parse("#0E1016"));
        Background = launcherBackground;
        BrowserHost.Background = launcherBackground;
        // NativeWebView retains its composition adapter across a normal visual
        // detach. Replace the control itself so the launcher cannot inherit the
        // transparent WebView2 adapter used by overlay mode.
        ReplaceBrowser(launcherBackground, offscreen: false);
        Browser.IsHitTestVisible = true;
        BrowserHost.IsHitTestVisible = true;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
        _overlayWidgetSized = false;
        _overlayPlayStateKnown = false;
        _overlayNativePlayStateKnown = false;
        _lastGameplayTraceBySource.Clear();
        _overlayIsPlaying = false;
        _overlayIsPaused = null;
        // Keep the collector session when returning to the launcher. The
        // next Tosu frame handles map/retry transitions, while resetting here
        // would make the preview briefly show a freshly empty window.
        _lastNativePauseCoachDiagnostic = string.Empty;
        _lastNativePauseCoachDiagnosticAt = default;
        _lastNativePollBoundaryDiagnostic = string.Empty;
        _lastNativePollBoundaryDiagnosticAt = default;
        _overlaySuppressedByPolicy = false;
        Volatile.Write(ref _overlayNativeDragPending, 0);
        _overlayVisibilityPolicy = OverlayVisibilityPolicy.Always;
        PostShadowRuntimeEvent(sequence => new VisibilityPolicyChanged(sequence, _overlayVisibilityPolicy));
        PostShadowRuntimeEvent(sequence => new OverlayModeChanged(sequence, false));
        Opacity = 1;
        Toolbar.IsVisible = true;
        RootGrid.RowDefinitions[0].Height = GridLength.Auto;
        SystemDecorations = SystemDecorations.Full;
        CanResize = true;
        Topmost = false;
        ShowInTaskbar = true;
        MinWidth = 650;
        MinHeight = 550;
        Position = _normalPosition;
        ClientSize = _normalClientSize;
        SetOverlayWindowVisibility(true);
        SetNativePresentationVisible(IsVisible);
        Dispatcher.UIThread.Post(() =>
        {
            if (_overlayMode || BrowserHost.Child is not null)
            {
                return;
            }

            try
            {
                BrowserHost.Child = Browser;
                NavigateCurrentAnalysis();
            }
            catch (Exception exception)
            {
                // A WebView recreation must not prevent the native launcher
                // HWND from being restored or focused after osu! exits.
                AppLogger.Error("Restoring launcher WebView", exception, userVisible: false);
            }
            finally
            {
                Browser.IsHitTestVisible = true;
                BrowserHost.IsHitTestVisible = true;
                try
                {
                    // Avalonia may have recreated the HWND while restoring
                    // decorations. Reapply the non-overlay styles to that
                    // final handle, otherwise a stale disabled/click-through
                    // state can survive on the launcher window.
                    _windowsOverlay.ReapplyNativeState(visible: true);
                }
                catch (Exception exception)
                {
                    AppLogger.Error("Restoring launcher native input", exception, userVisible: false);
                }

                try
                {
                    Activate();
                }
                catch (Exception exception)
                {
                    AppLogger.Error("Activating launcher window", exception, userVisible: false);
                }
            }
        });
    }

    private PixelRect GetOverlayWorkArea() =>
        Screens.ScreenFromWindow(this)?.WorkingArea ?? Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);

    private void ApplyOverlayGeometry(OverlayGeometry geometry)
    {
        if (_model is null || _isClosing)
        {
            return;
        }

        _lastOverlayGeometrySequence = geometry.Sequence;
        var target = new Size(geometry.ClientSize.Width, geometry.ClientSize.Height + OverlayToolbarHeight);
        var previous = _lastOverlayClientSize ?? ClientSize;
        var position = OverlaySizingModel.FitPosition(
            Position, previous, target, GetOverlayWorkArea(), OverlayDesktopScaling, geometry.Direction);
        _lastOverlayClientSize = target;
        if (ClientSize != target)
        {
            ClientSize = target;
        }

        if (Position != position)
        {
            Position = position;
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
        if (!_overlayMode || _isClosing || _activeOverlayLayoutId == 0)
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
            await Browser.InvokeScript(FormattableString.Invariant(
                $"window.__overlayHostRuntime?.setViewportLimit({layoutId},{limit.Width},{limit.Height});"));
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

    private void LogNativePollBoundary(string reason, string? detail = null)
    {
        var now = DateTimeOffset.UtcNow;
        if (string.Equals(reason, _lastNativePollBoundaryDiagnostic, StringComparison.Ordinal) &&
            now - _lastNativePollBoundaryDiagnosticAt < TimeSpan.FromSeconds(5))
        {
            return;
        }

        _lastNativePollBoundaryDiagnostic = reason;
        _lastNativePollBoundaryDiagnosticAt = now;
        AppLogger.Info(
            "PauseCoach native polling",
            $"source=native-http; boundary={reason}; overlayMode={_overlayMode}; modelReady={_model is not null}; " +
            $"pollInFlight={_overlayRealtimeHost.IsRequestInFlight}; cancellation={_overlayRealtimeHost.IsCancellationRequested}" +
            (string.IsNullOrWhiteSpace(detail) ? string.Empty : $"; detail={detail}"));
    }

    private void PostShadowRuntimeEvent(Func<long, OverlayRuntimeEvent> createEvent)
    {
        _runtimeCoordinator.TryPost(createEvent);
    }

    private void BeginNativePresentationSession()
    {
        long generation = _presentationDelivery.BeginDesktopPresentationSession();
        _shadowPresentationReady = false;
        _shadowPresentationVisible = false;
        UpdateOverlaySurfaceLiveness();
        // Advance the runtime surface generation even when the previous
        // surface was already hidden. An old WebView callback can otherwise
        // arrive before the new surface reports readiness and be accepted as
        // current feedback.
        PostShadowRuntimeEvent(sequence => new PresentationAvailabilityChanged(
            sequence,
            false,
            false,
            generation));
    }

    private void SetNativeBrowserReady(bool ready)
    {
        _presentationDelivery.SetDesktopBrowserReady(ready);
        if (_shadowPresentationReady == ready)
        {
            UpdateOverlaySurfaceLiveness();
            return;
        }

        _shadowPresentationReady = ready;
        RefreshWidgetPngButton();
        UpdateOverlaySurfaceLiveness();
        PostShadowRuntimeEvent(sequence => new PresentationAvailabilityChanged(
            sequence,
            _shadowPresentationReady,
            _shadowPresentationVisible,
            _presentationDelivery.DesktopSurfaceGeneration));
    }

    private void SetNativePresentationVisible(bool visible)
    {
        _presentationDelivery.SetDesktopPresentationVisible(visible);
        if (_shadowPresentationVisible == visible)
        {
            UpdateOverlaySurfaceLiveness();
            return;
        }

        _shadowPresentationVisible = visible;
        UpdateOverlaySurfaceLiveness();
        PostShadowRuntimeEvent(sequence => new PresentationAvailabilityChanged(
            sequence,
            _shadowPresentationReady,
            _shadowPresentationVisible,
            _presentationDelivery.DesktopSurfaceGeneration));
    }

    private void ShadowRuntimeCoordinator_TransitionApplied(
        object? sender,
        OverlayRuntimeTransition transition)
    {
        if (!transition.Accepted)
        {
            return;
        }

        if (transition.Event is RealtimeTelemetryReceived realtimeEvent)
        {
            RequestHeadlessPollForRealtime(realtimeEvent.Telemetry);
        }
        else if (transition.Event is AnalysisRequestFailed failure)
        {
            ReportWidgetFailure(L("widget_error.analyzer"), $"{failure.FailureCode}: {failure.FailureMessage}",
                restartAnalyzer: failure.FailureCode is "analysis_supervisor_unavailable" or "analysis_no_result");
        }

        OverlayRuntimeState previous = transition.Previous;
        OverlayRuntimeState next = transition.Next;
        bool important = previous.GameplayState != next.GameplayState
            || !string.Equals(previous.BeatmapId, next.BeatmapId, StringComparison.Ordinal)
            || !string.Equals(previous.SessionId, next.SessionId, StringComparison.Ordinal)
            || previous.OverlayMode != next.OverlayMode
            || !string.Equals(previous.VisibilityPolicy, next.VisibilityPolicy, StringComparison.Ordinal)
            || previous.OsuWindowMinimized != next.OsuWindowMinimized
            || previous.PresentationReady != next.PresentationReady
            || previous.PresentationVisible != next.PresentationVisible;
        bool affectsVisibility = transition.Event is RealtimeTelemetryReceived
            or OverlayModeChanged
            or OsuWindowStateChanged
            or VisibilityPolicyChanged;
        // The coordinator is the authoritative native realtime boundary.
        // Submit the reducer's accepted snapshot before posting the UI
        // visibility effect so a paused/results frame is the first frame
        // flushed when a hidden overlay becomes visible.
        if (important)
        {
            Dispatcher.UIThread.Post(() => ApplyCoordinatorRuntimeState(next, affectsVisibility));
        }

        if (!important)
        {
            return;
        }

        RealtimeAnalysisSnapshot? realtime = next.LatestRealtime;
        string signature = $"{transition.Event.GetType().Name}|{next.GameplayState}|{next.BeatmapId}|{next.SessionId}|{next.OverlayMode}|{next.OsuWindowMinimized}|{next.PresentationReady}|{next.PresentationVisible}";
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (string.Equals(signature, _lastShadowRuntimeDiagnostic, StringComparison.Ordinal)
            && now - _lastShadowRuntimeDiagnosticAt < TimeSpan.FromSeconds(5))
        {
            return;
        }

        _lastShadowRuntimeDiagnostic = signature;
        _lastShadowRuntimeDiagnosticAt = now;
        AppLogger.Debug(
            "Overlay runtime shadow transition",
            $"eventType={transition.Event.GetType().Name}; accepted=true; runtimeVersion={next.Version}; "
            + $"beatmapId={next.BeatmapId}; attemptId={next.SessionId}; mapTimeMs={realtime?.MapTimeMs}; "
            + $"gameplayState={next.GameplayState}; isPlaying={next.IsPlaying}; isPaused={next.IsPaused}; "
            + $"overlayMode={next.OverlayMode}; osuWindowMinimized={next.OsuWindowMinimized}; "
            + $"presentationReady={next.PresentationReady}; presentationVisible={next.PresentationVisible}; "
            + $"source={next.LastRealtimeSource}");
        // Parity is now observational only: the coordinator state drives the
        // visibility/presentation effects above, while this comparison records
        // drift in the transitional UI mirror for migration diagnostics.
        Dispatcher.UIThread.Post(() => CompareShadowRuntimeWithLegacy(
            next,
            includePresentation: transition.Event is PresentationAvailabilityChanged));
    }

    private void RequestHeadlessPollForRealtime(RealtimeTelemetryUpdate telemetry)
    {
        string beatmapId = telemetry.Sample.BeatmapId.Trim();
        if (string.IsNullOrWhiteSpace(beatmapId))
        {
            return;
        }

        string mods = string.Join(
            ',',
            telemetry.Sample.Mods
                .Where(static mod => !string.IsNullOrWhiteSpace(mod))
                .Select(static mod => mod.Trim().ToUpperInvariant())
                .OrderBy(static mod => mod, StringComparer.Ordinal));
        string hint = string.Join('|', beatmapId, telemetry.Sample.BeatmapHash?.Trim() ?? string.Empty, mods,
            telemetry.Sample.State == RealtimePlayState.Results ? "results" : string.Empty);
        if (string.Equals(hint, _lastHeadlessPollHint, StringComparison.Ordinal))
        {
            return;
        }

        _lastHeadlessPollHint = hint;
        _headlessAnalysisController?.RequestImmediatePoll(beatmapId);
    }

    private void RuntimeCoordinator_ViewStateChanged(
        object? sender,
        OverlayViewStateChangedEventArgs e)
    {
        if (_isClosing || _useManiaTracker)
        {
            return;
        }

        _presentationDelivery.Submit(e.ViewState);
    }

    private void ApplyCoordinatorRuntimeState(OverlayRuntimeState runtime, bool applyVisibility)
    {
        if (_isClosing)
        {
            return;
        }

        _overlayVisibilityPolicy = runtime.VisibilityPolicy;
        if (runtime.GameplayStateKnown)
        {
            _overlayPlayStateKnown = true;
            _overlayIsPlaying = runtime.IsPlaying;
            _overlayIsPaused = runtime.IsPaused;
            _overlaySuppressedByPolicy = !OverlayVisibilityPolicy.ShouldShow(
                runtime.VisibilityPolicy,
                runtime.IsPlaying,
                runtime.IsPaused);
            if (runtime.LatestRealtime is not null)
            {
                _overlayNativePlayStateKnown = true;
            }
        }

        if (!applyVisibility || !_overlayMode || !runtime.OverlayMode)
        {
            return;
        }

        SetOverlayWindowVisibility(OverlayVisibilityDerivation.ShouldShowNativeOverlay(runtime));
    }

    private void CompareShadowRuntimeWithLegacy(OverlayRuntimeState shadow, bool includePresentation)
    {
        if (_isClosing)
        {
            return;
        }

        var legacy = new OverlayRuntimeLegacyProjection(
            _overlayMode,
            _overlayPlayStateKnown,
            _overlayIsPlaying,
            _overlayIsPaused,
            _overlayVisibilityPolicy,
            _overlayWindow.IsMinimized,
            _shadowPresentationReady,
            _shadowPresentationVisible,
            _overlayWindowVisible);
        OverlayRuntimeParityResult parity = OverlayRuntimeParityComparer.Compare(shadow, legacy, includePresentation);
        if (parity.IsMatch)
        {
            return;
        }

        string signature = string.Join('|', parity.Differences);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (string.Equals(signature, _lastShadowRuntimeMismatch, StringComparison.Ordinal)
            && now - _lastShadowRuntimeMismatchAt < TimeSpan.FromSeconds(5))
        {
            return;
        }

        _lastShadowRuntimeMismatch = signature;
        _lastShadowRuntimeMismatchAt = now;
        AppLogger.Warning(
            "Overlay runtime shadow mismatch",
            $"runtimeVersion={shadow.Version}; eventSequence={shadow.LastEventSequence}; differences={signature}");
    }

    private void ApplyNativeRealtimeTelemetry(RealtimeTelemetryUpdate telemetry)
    {
        if (telemetry.Diagnostics.GameClient is { } client)
        {
            _model?.SetActiveGameClient(client);
        }

        PostShadowRuntimeEvent(sequence => new RealtimeTelemetryReceived(sequence, telemetry));
        _overlayNativePlayStateKnown = true;
        bool? isPlaying = telemetry.Snapshot.State switch
        {
            RealtimePlayState.Playing or RealtimePlayState.Paused => true,
            RealtimePlayState.Menu or RealtimePlayState.Results or RealtimePlayState.Replay or RealtimePlayState.Spectating => false,
            _ => null
        };
        bool? isPaused = telemetry.Snapshot.State == RealtimePlayState.Paused
            ? true
            : telemetry.Snapshot.State == RealtimePlayState.Playing
                ? false
                : null;
        TraceGameplayState("native-http", telemetry.RawStateName, telemetry.RawStateNumber, isPlaying, isPaused, telemetry.Sample.Focused);
        LogNativePauseCoachTelemetry(telemetry);
    }

    private void LogNativePauseCoachTelemetry(RealtimeTelemetryUpdate telemetry)
    {
        var snapshot = telemetry.Snapshot;
        bool? normalizedIsPlaying = snapshot.State switch
        {
            RealtimePlayState.Playing or RealtimePlayState.Paused => true,
            RealtimePlayState.Menu or RealtimePlayState.Results or RealtimePlayState.Replay or RealtimePlayState.Spectating => false,
            _ => null
        };
        bool? normalizedIsPaused = snapshot.State switch
        {
            RealtimePlayState.Paused => true,
            RealtimePlayState.Playing => false,
            _ => null
        };
        string signature = string.Join(
            '|',
            telemetry.RawStateName,
            telemetry.RawStateNumber?.ToString(CultureInfo.InvariantCulture) ?? "null",
            telemetry.RawPaused?.ToString() ?? "null",
            snapshot.State,
            snapshot.SessionId,
            snapshot.WidgetState,
            snapshot.BeatmapId);
        var now = DateTimeOffset.UtcNow;
        if (string.Equals(signature, _lastNativePauseCoachDiagnostic, StringComparison.Ordinal) &&
            now - _lastNativePauseCoachDiagnosticAt < TimeSpan.FromSeconds(5))
        {
            return;
        }

        _lastNativePauseCoachDiagnostic = signature;
        _lastNativePauseCoachDiagnosticAt = now;
        AppLogger.Info(
            "PauseCoach telemetry",
            $"source=native-http; rawState={telemetry.RawStateName}; number={telemetry.RawStateNumber?.ToString(CultureInfo.InvariantCulture) ?? "null"}; " +
            $"paused={telemetry.RawPaused?.ToString() ?? "null"}; normalized={snapshot.State}; " +
            $"normalizedIsPlaying={normalizedIsPlaying?.ToString() ?? "null"}; normalizedIsPaused={normalizedIsPaused?.ToString() ?? "null"}; " +
            $"map={snapshot.BeatmapId}; mapTime={snapshot.MapTimeMs}; score={snapshot.Score?.ToString(CultureInfo.InvariantCulture) ?? "null"}; " +
            $"accuracy={snapshot.Accuracy?.ToString(CultureInfo.InvariantCulture) ?? "null"}; " +
            $"hits={telemetry.JudgementTotal}; timingSamples={telemetry.HitErrorSampleCount}; " +
            $"session={snapshot.SessionId}; coach={snapshot.WidgetState}");
    }

    private Task PublishDesktopSnapshotAsync(OverlayViewState viewState)
    {
        Dispatcher.UIThread.VerifyAccess();
        string json = JsonSerializer.Serialize(viewState, _overlaySnapshotJsonOptions);
        // The renderer handles the event and performs one render. Calling its
        // exported function as well would rebuild the DOM twice and cause
        // visible jitter. The publisher guarantees this is the newest frame
        // for the current browser/document session.
        string script = "window.dispatchEvent(new CustomEvent('overlay:view-state',{detail:" + json + "}));";
        return Browser.InvokeScript(script);
    }

    private void UpdateOverlayVisibility()
    {
        if (!_overlayMode)
        {
            return;
        }

        OverlayRuntimeState runtime = _runtimeCoordinator.Current;
        if (runtime.OverlayMode && runtime.GameplayStateKnown)
        {
            SetOverlayWindowVisibility(OverlayVisibilityDerivation.ShouldShowNativeOverlay(runtime));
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
            : IsVisible;
        var expectedOpacity = visible ? GetOverlayOpacity() : 0d;
        if (_overlayWindowVisible == visible && actualVisible == visible && Math.Abs(Opacity - expectedOpacity) < 0.001)
        {
            SetNativePresentationVisible(_overlayMode && visible);
            return;
        }

        var previousOpacity = Opacity;
        try
        {
            if (hasNativeVisibility)
            {
                _overlayWindow.SetVisible(visible);
            }
            else if (visible)
            {
                Show();
            }
            else
            {
                Hide();
            }

            Opacity = visible ? GetOverlayOpacity() : 0;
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
                    : IsVisible;
                Opacity = nativeVisible ? GetOverlayOpacity() : 0;
                _overlayWindowVisible = nativeVisible;
                SetNativePresentationVisible(_overlayMode && nativeVisible);
            }
            catch
            {
                Opacity = previousOpacity;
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
            : IsVisible;
        AppLogger.Info(
            "Overlay gameplay state",
            $"visibilityPolicy={visibilityPolicy}; " +
            $"isPlaying={isPlaying}; paused={isPaused?.ToString() ?? "null"}; " +
            $"osuMinimized={_overlayWindow.IsMinimized}; " +
            $"requestedVisible={_overlayWindowVisible}; " +
            $"nativeVisible={nativeVisible}; opacity={Opacity:0.##}");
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

        _model.Settings.OverlayX = Position.X;
        _model.Settings.OverlayY = Position.Y;
        _model.Settings.OverlayWidth = (int)Math.Ceiling(ClientSize.Width * OverlayDesktopScaling);
        _model.Settings.OverlayHeight = (int)Math.Ceiling(ClientSize.Height * OverlayDesktopScaling);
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

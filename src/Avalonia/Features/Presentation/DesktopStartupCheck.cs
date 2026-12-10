using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.Views;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class DesktopStartupCheck(IClassicDesktopStyleApplicationLifetime desktop)
{
    public const string Argument = "--verify-desktop";
    public const string LazerRatingArgument = "--verify-lazer-rating";
    public bool VerifyLazerRating => desktop.Args is [LazerRatingArgument, _];

    private const string TrackerPage = """
        (() => {
            if (document.title === 'Lazer Graphite') {
                const field = id => document.getElementById(id)?.textContent.replace(',', '.');
                const card = document.querySelector('.card');
                const footer = document.getElementById('last-play');
                const values = document.getElementById('last-values');
                const chips = document.querySelector('.practice-chips:not([hidden])');
                const chipRow = chips ? chips.offsetHeight + parseFloat(getComputedStyle(chips).marginTop) +
                    parseFloat(getComputedStyle(chips).marginBottom) : 0;
                const fits = footer && values && footer.offsetHeight >= 33 && values.scrollWidth <= values.clientWidth + 1 &&
                    values.getBoundingClientRect().bottom <= footer.getBoundingClientRect().bottom + 1 &&
                    Math.abs(card.getBoundingClientRect().bottom - footer.getBoundingClientRect().bottom) <= 2;
                return String(card?.offsetWidth === 360 && Math.abs(card.offsetHeight - footer.offsetHeight - chipRow - 131) <= 2 &&
                    fits && field('msd') === '21.42' &&
                    field('rc-level') === 'Gamma+' && field('ln-level') === '4+' &&
                    !document.getElementById('last-play').hidden);
            }
            const layout = document.documentElement.classList;
            const horizontal = layout.contains('overlay-layout-mania-tracker-like');
            const radar = layout.contains('overlay-layout-companella-radar');
            const rating = document.querySelector(horizontal ? '#overlay-summary-overall' : '#overlay-summary-msd');
            const dan = document.getElementById('overlay-summary-rc-dan-value');
            const rate = document.getElementById('overlay-comp-rate');
            if (!rating || rating.hidden || rating.getBoundingClientRect().width <= 0 ||
                rate?.textContent.trim() !== '0.95×')
                return 'false';

            const chart = document.getElementById('overlay-comp-chart');
            if (radar) {
                const tiles = [...document.querySelectorAll('.overlay-comp-summary-dan')];
                const result = document.getElementById('overlay-play-result');
                const card = chart.closest('[data-overlay-host-root]');
                const height = card.offsetHeight;
                const badgesFit = tiles.length === 2 && tiles.every(tile => tile.offsetWidth === tile.offsetHeight &&
                    tile.offsetWidth > 0 && tile.querySelector('[data-dan-image]'));
                const star = document.getElementById('overlay-summary-star');
                const method = document.getElementById('overlay-summary-star-method');
                const panel = star.closest('.overlay-comp-summary-rating').getBoundingClientRect();
                const ratingFits = method.textContent === 'Companella' && [method, star, rating].every(field => {
                    const bounds = field.getBoundingClientRect();
                    return field.clientHeight > 0 && field.scrollHeight <= field.clientHeight + 1 &&
                        bounds.top >= panel.top && bounds.bottom <= panel.bottom;
                });
                if (result.hidden) return 'false';
                try {
                    result.hidden = true;
                    return String(ratingFits && badgesFit && card.offsetHeight < height && rating.textContent === '21.42 MSD · MinaCalc');
                } finally {
                    result.hidden = false;
                }
            }
            if (dan?.textContent !== '≈ 7.34' || document.getElementById('overlay-summary-ln-dan-value')?.textContent !== '≈ 4.18')
                return 'false';
            const labels = Array.from(chart.querySelectorAll('.overlay-comp-label'), label => label.textContent).join(',');
            const sortedSkills = 'Technical,Stream,Jumpstream,Stamina,Handstream,Chordjack,JackSpeed';
            if (!horizontal)
                return String(rating.textContent === '21.42 MSD · MinaCalc' && labels === (document.documentElement.lang === 'ru' ? 'Общий,' : 'Overall,') + sortedSkills);

            const card = chart.closest('[data-overlay-host-root]');
            const result = document.getElementById('overlay-play-result');
            const graph = document.getElementById('overlay-play-accuracy');
            const playDan = document.getElementById('overlay-play-dan-value');
            if (!card || result.hidden || graph.hidden || labels !== sortedSkills + ',LN' || card.offsetHeight !== 464 || card.offsetWidth > 520)
                return 'false';

            const cardBounds = card.getBoundingClientRect();
            const resultBounds = result.getBoundingClientRect();
            const graphBounds = graph.getBoundingClientRect();
            const headBounds = document.querySelector('.overlay-play-result-head').getBoundingClientRect();
            const rcRank = document.getElementById('overlay-summary-rc-dan');
            const lnRank = document.getElementById('overlay-summary-ln-dan');
            const ranksAreProminent = rcRank.textContent === 'Gamma' && parseFloat(getComputedStyle(rcRank).fontSize) >= 18 &&
                parseFloat(getComputedStyle(lnRank, '::before').height) >= 34;
            const fixedResultSlot = () => card.offsetHeight === 464 && card.getBoundingClientRect().bottom === cardBounds.bottom;
            const fit = (outer, content) => content.width > 0 && content.height > 0 &&
                content.top >= outer.top && content.bottom <= outer.bottom && content.left >= outer.left && content.right <= outer.right;
            const danCards = [...document.querySelectorAll('.overlay-comp-summary-dan')];
            const danFits = danCards.length === 2 && danCards.every(card => {
                const bounds = card.getBoundingClientRect();
                const fields = card.querySelectorAll('.overlay-comp-summary-label, .overlay-comp-summary-dan-chip, .overlay-comp-summary-value, .overlay-comp-summary-note');
                return [...fields].filter(field => field.textContent.trim() || field.hasAttribute('data-dan-badge')).every(field => {
                    const rectangles = [field.getBoundingClientRect()];
                    if (field.textContent.trim()) {
                        const text = document.createRange();
                        text.selectNodeContents(field);
                        rectangles.push(text.getBoundingClientRect());
                    }
                    return rectangles.every(content => fit(bounds, content));
                });
            });
            const contentFits = fit(resultBounds, headBounds) && fit(resultBounds, graphBounds) && graphBounds.left >= headBounds.right &&
                [...chart.children].every(row => row.getBoundingClientRect().bottom <= resultBounds.top) &&
                cardBounds.bottom - resultBounds.bottom <= 14 * cardBounds.height / card.offsetHeight;

            let slotIsStable;
            try {
                graph.hidden = true;
                const graphlessResult = fixedResultSlot() && result.getBoundingClientRect().bottom === resultBounds.bottom;
                result.hidden = true;
                slotIsStable = graphlessResult && fixedResultSlot();
            } finally {
                result.hidden = false;
                graph.hidden = false;
            }
            return String(rating.textContent === '21.42' &&
                document.getElementById('overlay-summary-overall-method')?.textContent === 'MinaCalc' &&
                danFits && ranksAreProminent && danCards.every(card => card.querySelector('.has-dan-image')) &&
                lnRank.textContent === '' &&
                playDan.textContent === '≈ 5+' && contentFits && slotIsStable);
        })()
        """;

    public static LocalGameFrame TrackerFixture
    {
        get;
    } = new(true, "tracker.local_ready", new OverlayViewState
    {
        Version = 1,
        Producer = "local",
        BeatmapId = "123456",
        Beatmap = new() { Id = "123456", Title = "Tracker fixture", Artist = "Mania" },
        Difficulty = new()
        {
            Keys = 4,
            ChartRate = 0.95,
            StarRating = 4.82,
            StarRatingAlgorithm = "Companella",
            MsdProvider = "MinaCalc",
            PerformanceMsd = 18.30,
            PerformanceAccuracy = 0.97,
            PerformanceDan = new()
            {
                SystemId = "rc-dan",
                Value = "5+"
            },
            PerformanceAccuracyTimeline = [new(0, 0.9), new(800, 0.97)]
        },
        Skills =
        [
            new() { Id = "skills.overall", Label = "Overall", Value = 21.42, NormalizedValue = 0.43 },
            new() { Id = "skills.stream", Label = "Stream", Value = 18, NormalizedValue = 0.36 },
            new() { Id = "skills.technical", Label = "Technical", Value = 20, NormalizedValue = 0.4 },
            new() { Id = "skills.jumpstream", Label = "Jumpstream", Value = 17 },
            new() { Id = "skills.stamina", Label = "Stamina", Value = 16 },
            new() { Id = "skills.handstream", Label = "Handstream", Value = 15 },
            new() { Id = "skills.chordjack", Label = "Chordjack", Value = 14 },
            new() { Id = "skills.jackspeed", Label = "JackSpeed", Value = 13 },
            new() { Id = "skills.ln", Label = "LN", Value = 12 }
        ],
        Ranks =
        [
            new() { SystemId = "rc-dan", Value = "Reform Gamma+", NumericValue = 7.34, IsPrimary = true },
            new() { SystemId = "ln-dan", Value = "LN 4+", NumericValue = 4.18 }
        ]
    });

    public async Task VerifyAsync(
        MainWindow window, Func<NativeWebView> currentBrowser, string expectedTitle, Action navigate, Action navigateTracker,
        Func<NativeWebView, Task>? verifyOverlay)
    {
        var loadingPage = $$"""
            (() => {
                const heading = document.querySelector('.box h1');
                return String(heading?.textContent === {{JsonSerializer.Serialize(expectedTitle)}} &&
                    heading.getBoundingClientRect().width > 0 &&
                    getComputedStyle(document.body).display === 'grid');
            })()
            """;
        await VerifyPageAsync(currentBrowser, loadingPage, "loading page", navigate);

        await VerifyPageAsync(currentBrowser, TrackerCardProbe, "Mania Tracker card", navigateTracker);
        var browser = currentBrowser();

        if (!window.IsVisible || window.ClientSize.Width <= 0 || window.ClientSize.Height <= 0)
        {
            throw new InvalidOperationException("The launcher did not open a visible window.");
        }

        VerifyLauncherPanels(window, browser);

        if (window.FindControl<TabStrip>("LibraryClient") is not null)
        {
            throw new InvalidOperationException("The osu!mania launcher should open without a game library switcher.");
        }

        if (OperatingSystem.IsWindows())
        {
            if (window.WindowDecorations != WindowDecorations.BorderOnly || window.ExtendClientAreaToDecorationsHint)
            {
                throw new InvalidOperationException("The launcher caption requires a resizable border without system caption buttons.");
            }
            if (browser.Focusable || browser.Focus() || !browser.IsHitTestVisible)
            {
                throw new InvalidOperationException("The Windows widget must receive pointer input without taking keyboard focus.");
            }

            // Activation can deliver routed focus events even when Focus() was rejected.
            browser.RaiseEvent(new FocusChangedEventArgs(InputElement.GotFocusEvent) { NewFocusedElement = browser });
            browser.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = browser });
            window.Activate();
        }

        if (verifyOverlay is not null)
        {
            await verifyOverlay(browser);
        }

        AppLogger.Info("Desktop startup check", "Launcher window and WebView loaded successfully.");
        if (OperatingSystem.IsMacOS())
        {
            await window.PrepareWebViewShutdownAsync();
        }
        desktop.Shutdown();
    }

    private static void VerifyLauncherPanels(Window window, NativeWebView browser)
    {
        var tabs = window.GetControl<TabStrip>("LauncherTabs");
        var settings = window.GetControl<TabStripItem>("SettingsTab");
        var settingsPanel = window.GetControl<ScrollViewer>("SettingsPanel");
        var skins = window.GetControl<ListBox>("SkinSelector");
        var files = window.GetControl<Button>("OpenSkinsFolderButton");
        var openOverlay = window.GetControl<Button>("OverlayButton");
        var selection = skins.SelectedItem;
        if (!skins.IsEffectivelyVisible || selection is null || settingsPanel.IsEffectivelyVisible)
        {
            throw new InvalidOperationException($"Unexpected skin panel on startup: skins={skins.IsEffectivelyVisible}, selected={skins.SelectedIndex}, settings={settingsPanel.IsEffectivelyVisible}.");
        }

        tabs.SelectedItem = settings;
        window.UpdateLayout();
        if (skins.IsEffectivelyVisible || !settingsPanel.IsEffectivelyVisible || !files.IsEffectivelyVisible || !openOverlay.IsEffectivelyVisible ||
            browser.IsEffectivelyVisible)
        {
            throw new InvalidOperationException("The settings tab must show skin management and the overlay action in its own panel.");
        }

        tabs.SelectedItem = window.GetControl<TabStripItem>("WidgetTab");
        window.UpdateLayout();
        if (!skins.IsEffectivelyVisible || settingsPanel.IsEffectivelyVisible || skins.SelectedItem != selection)
        {
            throw new InvalidOperationException("Returning from settings must restore the same selected skin.");
        }
    }

    private const string TrackerCardProbe = "String(!!document.querySelector('#folder-skin-host[data-skin-ready=true][data-skin-sized] iframe') && window.__overlayLatestViewState?.beatmapId === '123456')";

    public static Task VerifyTrackerCardAsync(NativeWebView browser, Action? navigate = null) =>
        VerifyPageAsync(() => browser, TrackerCardProbe, "Mania Tracker card", navigate);

    public static async Task VerifyFolderSkinAsync(ListBox selector, NativeWebView browser, Action reload)
    {
        var previous = (ListBoxItem)selector.SelectedItem!;
        var expectedTitle = JsonSerializer.Serialize(BuiltInSkinFolders.ForLayout((string)previous.Tag!, BuiltInSkinFolders.Root).Name);
        var library = new FolderSkins();
        var name = "WebView fixture " + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(library.Root, name);
        Directory.CreateDirectory(Path.Combine(directory, "js"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "index.html"),
                """<!doctype html><meta charset="utf-8"><link rel="stylesheet" href="skin.css"><output></output><script type="module" src="js/render.js"></script>""");
            await File.WriteAllTextAsync(Path.Combine(directory, "skin.css"), "output { color: rgb(42, 43, 44); }");
            await File.WriteAllTextAsync(Path.Combine(directory, "js", "render.js"), """
                import { subscribe, setSize } from "../skin-api.js";
                const badge = new Image();
                badge.src = "./dan-images/reform/1.svg";
                await badge.decode();
                subscribe(state => {
                    const output = document.querySelector("output");
                    output.textContent = state.difficulty.performanceMsd;
                    if (output.textContent === "18.3" && state.source === "lazer" &&
                        getComputedStyle(output).color === "rgb(42, 43, 44)") setSize(371, 173);
                });
                """);
            reload();
            selector.SelectedItem = selector.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, FolderSkins.Prefix + name));
            await WaitForScriptAsync("String(document.querySelector('#folder-skin-host')?.offsetWidth === 371)");
            // Inspect each copy inside its own frame, with the same origin rules as a real skin.
            foreach (var original in Directory.EnumerateDirectories(BuiltInSkinFolders.Root))
            {
                var copyName = Path.GetFileName(original) + " " + Guid.NewGuid().ToString("N");
                var copy = Path.Combine(library.Root, copyName);
                try
                {
                    foreach (var file in Directory.EnumerateFiles(original, "*", SearchOption.AllDirectories))
                    {
                        var target = Path.Combine(copy, Path.GetRelativePath(original, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(file, target);
                    }
                    AppLogger.Info("Desktop startup check", "Checking copied skin " + Path.GetFileName(original));
                    await File.AppendAllTextAsync(Path.Combine(copy, "skin.js"), $$"""

                        subscribe(state => {
                          if (state.beatmap?.id === "123456" && ({{TrackerPage}}) === "true") {
                            // Signal after the skin has reported layout changes for this state.
                            queueMicrotask(() => setSize(373, 181));
                          }
                        });
                        """);
                    reload();
                    selector.SelectedItem = selector.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, FolderSkins.Prefix + copyName));
                    var title = JsonSerializer.Serialize(copyName);
                    await WaitForScriptAsync($"String(document.querySelector('#folder-skin-host iframe')?.title === {title} && document.querySelector('#folder-skin-host')?.offsetWidth === 373)");
                }
                finally
                {
                    selector.SelectedItem = previous;
                    await WaitForScriptAsync($"String(document.querySelector('#folder-skin-host[data-skin-ready=true][data-skin-sized] iframe')?.title === {expectedTitle})");
                    if (Directory.Exists(copy))
                    {
                        Directory.Delete(copy, recursive: true);
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
            reload();
        }

        async Task WaitForScriptAsync(string script)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                while ((await browser.InvokeScript(script).WaitAsync(timeout.Token))?.Trim('"') != "true")
                {
                    await Task.Delay(50, timeout.Token);
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                var observed = await browser.InvokeScript("JSON.stringify([document.querySelector('#folder-skin-host iframe')?.title,document.querySelector('#folder-skin-host')?.offsetWidth])");
                throw new TimeoutException("Skin verification timed out. Expected " + script + "; observed " + observed);
            }
        }
    }

    public static async Task VerifyBuiltInSkinMenuAsync(ListBox selector, NativeWebView browser, string expectedLayout,
        params ListBoxItem[] builtInItems)
    {
        if (!selector.Items.Take(builtInItems.Length).SequenceEqual(builtInItems) || selector.SelectedItem is not ListBoxItem { Tag: string id } || id != expectedLayout)
        {
            throw new InvalidOperationException("The skin menu did not resolve to a built-in skin with Custom paused.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await browser.InvokeScript("String(document.documentElement.classList.contains('overlay-layout-custom'))")
            .WaitAsync(timeout.Token);
        if (!string.Equals(result?.Trim('"'), "false", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The widget applied a custom stylesheet with Custom paused.");
        }

        AppLogger.Info("Desktop startup check", "The menu and widget use built-in skins with Custom paused.");
    }

    public async Task VerifyCustomSkinMenuAsync(ListBox selector, ListBoxItem customOption)
    {
        var previous = selector.SelectedItem;
        var items = selector.Items.ToArray();
        selector.SelectedItem = customOption;
        if (!ReferenceEquals(selector.SelectedItem, customOption) || !selector.Items.SequenceEqual(items))
        {
            throw new InvalidOperationException("Custom changed the selection or list while the selector was committing the choice.");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        CustomWidgetSkinDialog? dialog;
        while ((dialog = desktop.Windows.OfType<CustomWidgetSkinDialog>().FirstOrDefault(window => window.IsVisible)) is null)
        {
            await Task.Delay(25, timeout.Token);
        }

        await VerifyDesignBriefAsync(dialog, timeout.Token);
        await VerifyCustomSkinPreviewAsync(dialog, timeout.Token);
        dialog.Close();
        if (!ReferenceEquals(selector.SelectedItem, previous) || !selector.Items.SequenceEqual(items))
        {
            throw new InvalidOperationException("Closing the Custom dialog changed the selected skin or the saved options.");
        }

        AppLogger.Info("Desktop startup check", "Custom opened after the selection settled and preserved the selected skin and skin list.");
    }

    private static async Task VerifyDesignBriefAsync(CustomWidgetSkinDialog dialog, CancellationToken cancellationToken)
    {
        var brief = dialog.FindControl<TextBox>("DesignBriefBox") ?? throw new InvalidOperationException("The skin design brief is missing.");
        var prompt = dialog.FindControl<TextBox>("PromptBox") ?? throw new InvalidOperationException("The assembled skin prompt is missing.");
        const string request = "Put the last play next to the chart title and hide the difficulty graph.";
        brief.Text = request;
        while (prompt.Text?.Contains(request, StringComparison.Ordinal) != true)
        {
            await Task.Delay(25, cancellationToken);
        }

        if (prompt.Text.IndexOf(request, StringComparison.Ordinal) >= prompt.Text.IndexOf("`html.overlay-layout-custom`", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The design brief should appear before the CSS reference.");
        }

        AppLogger.Info("Desktop startup check", "The Custom design brief appeared before the CSS reference in the assembled prompt.");
    }

    private async Task VerifyCustomSkinPreviewAsync(CustomWidgetSkinDialog dialog, CancellationToken cancellationToken)
    {
        var tab = dialog.FindControl<TabItem>("PreviewTab") ?? throw new InvalidOperationException("The Custom preview tab is missing.");
        var host = dialog.FindControl<Border>("PreviewHost") ?? throw new InvalidOperationException("The Custom preview surface is missing.");
        var choices = dialog.FindControl<ComboBox>("PreviewSkinSelector") ?? throw new InvalidOperationException("The preview skin selector is missing.");
        var delete = dialog.FindControl<Button>("DeleteSkinButton") ?? throw new InvalidOperationException("The Delete skin button is missing.");
        tab.IsSelected = true;

        const string verifyCard = """
            (() => {
                const card = document.querySelector('[data-overlay-host-root]');
                const size = card?.getBoundingClientRect();
                return String(document.documentElement.classList.contains('overlay-layout-custom') &&
                    document.getElementById('overlay-summary-msd')?.textContent.includes('21.42') &&
                    document.getElementById('overlay-play-result-value')?.textContent.includes('18.3') &&
                    size?.width > 0 && getComputedStyle(card).visibility === 'visible' &&
                    size.right <= window.innerWidth + 2 && size.bottom <= window.innerHeight + 2);
            })()
            """;
        while (true)
        {
            if (host.Child is NativeWebView browser && browser.TryGetPlatformHandle() is IWindowsWebView2PlatformHandle)
            {
                var result = await browser.InvokeScript(verifyCard).WaitAsync(cancellationToken);
                if (string.Equals(result?.Trim('"'), "true", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }

            await Task.Delay(25, cancellationToken);
        }

        if (delete.IsEnabled)
        {
            throw new InvalidOperationException("The draft can be selected for deletion.");
        }

        if (choices.Items.Count > 1)
        {
            choices.SelectedIndex = 1;
            if (!delete.IsEnabled)
            {
                throw new InvalidOperationException("A saved skin cannot be selected for deletion.");
            }

            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            MessageDialog? confirmation;
            while ((confirmation = desktop.Windows.OfType<MessageDialog>().FirstOrDefault(window => window.IsVisible)) is null)
            {
                await Task.Delay(25, cancellationToken);
            }

            confirmation.Close(false);
            while (!delete.IsEffectivelyEnabled)
            {
                await Task.Delay(25, cancellationToken);
            }
        }

        AppLogger.Info("Desktop startup check", "Custom preview rendered a sample chart and kept deletion limited to saved skins.");
    }

    private static async Task VerifyPageAsync(Func<NativeWebView> currentBrowser, string script, string pageName, Action? navigate)
    {
        var navigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                navigation.TrySetResult();
            }
        }

        var browser = currentBrowser();
        browser.NavigationCompleted += NavigationCompleted;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (navigate is not null)
            {
                navigate();
                await navigation.Task.WaitAsync(timeout.Token);
            }
            while (true)
            {
                var next = currentBrowser();
                if (!ReferenceEquals(next, browser))
                {
                    browser.NavigationCompleted -= NavigationCompleted;
                    browser = next;
                    browser.NavigationCompleted += NavigationCompleted;
                }

                string? result;
                try
                {
                    if (browser.TryGetPlatformHandle() is null)
                    {
                        await Task.Delay(50, timeout.Token);
                        continue;
                    }

                    result = await browser.InvokeScript(script).WaitAsync(timeout.Token);
                }
                catch (InvalidOperationException) when (browser.TryGetPlatformHandle() is null || !ReferenceEquals(browser, currentBrowser()))
                {
                    continue;
                }
                if (ReferenceEquals(browser, currentBrowser()) && string.Equals(result?.Trim('"'), "true", StringComparison.OrdinalIgnoreCase))
                {
                    if (navigate is not null && OperatingSystem.IsWindows() && browser.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle)
                    {
                        throw new InvalidOperationException($"The launcher did not initialize WebView2. WebView: {browser.AdapterInfo}");
                    }
                    break;
                }

                await Task.Delay(100, timeout.Token);
            }
        }
        catch (OperationCanceledException exception)
        {
            string? state;
            try
            {
                state = await browser.InvokeScript("""
                    JSON.stringify({ tracker: !!document.querySelector('#tracker-host'),
                        frame: document.querySelector('#folder-skin-host iframe')?.title,
                        sized: !!document.querySelector('#folder-skin-host[data-skin-ready=true][data-skin-sized]'),
                        fixtureReceived: window.__overlayLatestViewState?.beatmapId === '123456' })
                    """).WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (Exception diagnosticError) when (diagnosticError is InvalidOperationException or TimeoutException)
            {
                state = diagnosticError.Message;
            }
            throw new TimeoutException($"The {pageName} did not render within 30 seconds. Page: {state}. WebView: {browser.AdapterInfo}", exception);
        }
        finally
        {
            browser.NavigationCompleted -= NavigationCompleted;
        }
    }

    public void Fail() => desktop.Shutdown(1);
}

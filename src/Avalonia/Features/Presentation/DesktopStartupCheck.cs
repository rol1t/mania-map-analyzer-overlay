using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class DesktopStartupCheck(IClassicDesktopStyleApplicationLifetime desktop)
{
    public const string Argument = "--verify-desktop";
    public const string LazerRatingArgument = "--verify-lazer-rating";
    public bool VerifyLazerRating => desktop.Args is [LazerRatingArgument, _];

    private const string TrackerPage = """
        (() => {
            const layout = document.documentElement.classList;
            const horizontal = layout.contains('overlay-layout-mania-tracker-like');
            const radar = layout.contains('overlay-layout-companella-radar');
            const rating = document.querySelector(horizontal ? '#overlay-summary-overall' : '#overlay-summary-msd');
            const dan = document.getElementById('overlay-summary-rc-dan-value');
            const rate = document.getElementById('overlay-comp-rate');
            if (!rating || rating.hidden || rating.getBoundingClientRect().width <= 0 ||
                !dan?.textContent.includes('7.34') || rate?.textContent.trim() !== '· 0.95×')
                return 'false';

            const chart = document.getElementById('overlay-comp-chart');
            const labels = Array.from(chart.querySelectorAll('.overlay-comp-label'), label => label.textContent).join(',');
            const sortedSkills = 'Technical,Stream,Jumpstream,Stamina,Handstream,Chordjack,JackSpeed';
            if (!horizontal)
                return String(rating.textContent === '21.42 MSD · ManiaTracker API' && (radar || labels === 'Overall,' + sortedSkills));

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
                document.getElementById('overlay-summary-overall-method')?.textContent === 'ManiaTracker API' &&
                danFits && ranksAreProminent && danCards.every(card => card.querySelector('.has-dan-image')) &&
                lnRank.textContent === '' &&
                playDan.textContent === '≈ 5+' && contentFits && slotIsStable);
        })()
        """;

    public static ManiaTrackerFrame TrackerFixture
    {
        get;
    } = new(true, "tracker.ready", new OverlayViewState
    {
        Version = 1,
        Producer = "mania-tracker",
        BeatmapId = "123456",
        Beatmap = new() { Id = "123456", Title = "Tracker fixture", Artist = "Mania" },
        Difficulty = new()
        {
            Keys = 4,
            ChartRate = 0.95,
            StarRating = 4.82,
            MsdProvider = ManiaTrackerChartRatings.ProviderName,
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
            new() { SystemId = "ln-dan", Value = "LN 4+" }
        ]
    });

    public async Task VerifyAsync(
        Window window, NativeWebView browser, string expectedTitle, Action navigate, Action navigateTracker, Func<Task>? verifyOverlay)
    {
        var loadingPage = $$"""
            (() => {
                const heading = document.querySelector('.box h1');
                return String(heading?.textContent === {{JsonSerializer.Serialize(expectedTitle)}} &&
                    heading.getBoundingClientRect().width > 0 &&
                    getComputedStyle(document.body).display === 'grid');
            })()
            """;
        await VerifyPageAsync(browser, loadingPage, "loading page", navigate);

        await VerifyTrackerCardAsync(browser, navigateTracker);

        if (!window.IsVisible || window.ClientSize.Width <= 0 || window.ClientSize.Height <= 0)
        {
            throw new InvalidOperationException("The launcher did not open a visible window.");
        }

        if (OperatingSystem.IsWindows())
        {
            if (browser.Focusable || browser.Focus() || !browser.IsHitTestVisible)
            {
                throw new InvalidOperationException("The Windows widget must receive pointer input without taking keyboard focus.");
            }

            window.Activate();
        }

        if (verifyOverlay is not null)
        {
            await verifyOverlay();
        }

        AppLogger.Info("Desktop startup check", "Launcher window and WebView loaded successfully.");
        desktop.Shutdown();
    }

    public static Task VerifyTrackerCardAsync(NativeWebView browser, Action navigate) =>
        VerifyPageAsync(browser, TrackerPage, "Mania Tracker card", navigate);

    private static async Task VerifyPageAsync(NativeWebView browser, string script, string pageName, Action navigate)
    {
        var navigation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                navigation.TrySetResult();
            }
        }

        browser.NavigationCompleted += NavigationCompleted;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            navigate();
            await navigation.Task.WaitAsync(timeout.Token);
            if (OperatingSystem.IsWindows() && browser.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle)
            {
                throw new InvalidOperationException($"The launcher did not initialize WebView2. WebView: {browser.AdapterInfo}");
            }

            while (true)
            {
                var result = await browser.InvokeScript(script).WaitAsync(timeout.Token);
                if (string.Equals(result?.Trim('"'), "true", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                await Task.Delay(100, timeout.Token);
            }
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException($"The {pageName} did not render within 30 seconds. WebView: {browser.AdapterInfo}", exception);
        }
        finally
        {
            browser.NavigationCompleted -= NavigationCompleted;
        }
    }

    public void Fail() => desktop.Shutdown(1);
}

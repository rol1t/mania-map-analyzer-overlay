using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Analyzers;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LazerCalculatorLifecycleTests
{
    private static readonly LazerPlayMsdInput _chart = new("chart", 0.98, [1, 0, 0, 0, 0, 0], [], 4, 0, 8, 1, null);

    [Fact]
    public async Task ReusesTheCalculatorAndRejectsLateResultsAfterCancellation()
    {
        var calculator = new LazerPlayMsdCalculator();
        using var stop = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var firstJob = calculator.CalculateAsync(_chart, stop.Token);
        var first = await calculator.NextAsync(0, timeout.Token);
        Assert.Equal("chart", first.Job?.Input.Beatmap);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstJob);
        var secondJob = calculator.CalculateAsync(_chart with
        {
            RawBeatmap = "next chart"
        }, timeout.Token);
        var second = await calculator.NextAsync(first.Revision, timeout.Token);
        Assert.Equal("next chart", second.Job?.Input.Beatmap);
        Assert.False(calculator.TryComplete(first.Revision, Rating(20)));
        Assert.False(secondJob.IsCompleted);
        Assert.True(calculator.TryComplete(second.Revision, Rating(31)));
        Assert.Equal(31, (await secondJob)?.Msd);
    }

    [Fact]
    public async Task AllowsOnlyOneJobAndKeepsTheWorkerAfterSuccess()
    {
        var calculator = new LazerPlayMsdCalculator();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        var firstJob = calculator.CalculateAsync(_chart, token);
        var first = await calculator.NextAsync(0, token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => calculator.CalculateAsync(_chart, token));

        Assert.True(calculator.TryComplete(first.Revision, Rating(20)));
        Assert.Equal(20, (await firstJob)?.Msd);
        Assert.Null((await calculator.NextAsync(first.Revision, token)).Job);

        var nextJob = calculator.CalculateAsync(_chart with
        {
            PracticeOnly = true
        }, token);
        var next = await calculator.NextAsync(first.Revision, token);
        Assert.Equal("practice", next.Job?.Mode);
        Assert.True(calculator.TryComplete(next.Revision, Rating(25)));
        Assert.Equal(25, (await nextJob)?.Msd);
    }

    [Fact]
    public async Task TimeoutInvalidatesTheJobAndWakesTheWaitingDocument()
    {
        var calculator = new LazerPlayMsdCalculator();
        using var stop = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var job = calculator.CalculateAsync(_chart, stop.Token);
        var current = await calculator.NextAsync(0, timeout.Token);
        var waitingDocument = calculator.NextAsync(current.Revision, timeout.Token);
        Assert.False(waitingDocument.IsCompleted);

        stop.CancelAfter(TimeSpan.FromMilliseconds(20));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
        var idle = await waitingDocument;
        Assert.True(idle.Revision > current.Revision);
        Assert.Null(idle.Job);
        Assert.False(calculator.TryComplete(current.Revision, Rating(22)));
    }

    [Fact]
    public async Task AContentProcessExitStopsTheCurrentCalculatorGeneration()
    {
        var calculator = new LazerPlayMsdCalculator();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        var job = calculator.CalculateAsync(_chart, token);
        var current = await calculator.NextAsync(0, token);
        calculator.Abort("Content process exited.");

        var exception = await Assert.ThrowsAsync<IOException>(() => job);
        Assert.Equal("Content process exited.", exception.Message);
        Assert.False(calculator.TryComplete(current.Revision, Rating(23)));
        Assert.True(calculator.IsFaulted);
        await Assert.ThrowsAsync<IOException>(() => calculator.CalculateAsync(_chart, token));
    }

    [Fact]
    public async Task AModuleLoadFailureDoesNotBreakTheNextJob()
    {
        var calculator = new LazerPlayMsdCalculator();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        var job = calculator.CalculateAsync(_chart, token);
        var current = await calculator.NextAsync(0, token);
        Assert.True(calculator.TryComplete(current.Revision, JsonSerializer.SerializeToElement(new
        {
            error = "unavailable"
        })));
        await Assert.ThrowsAsync<InvalidOperationException>(() => job);

        var next = calculator.CalculateAsync(_chart, token);
        var active = await calculator.NextAsync(current.Revision, token);
        Assert.True(calculator.TryComplete(active.Revision, Rating(27)));
        Assert.Equal(27, (await next)?.Msd);
    }

    [Fact]
    public async Task LoopbackJobsRequireThePageCapability()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        await using var server = new LazerCalculatorServer();
        await server.StartAsync(token);
        using var browser = new HttpClient { BaseAddress = server.Page };
        using var denied = await browser.GetAsync("/calculator/job?after=0", token);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        var job = server.Calculator.CalculateAsync(_chart, token);
        var current = await server.Calculator.NextAsync(0, token);
        using var rejectedReply = await browser.PostAsJsonAsync($"/calculator/job/{current.Revision}", Rating(12), token);
        Assert.Equal(HttpStatusCode.NotFound, rejectedReply.StatusCode);

        browser.DefaultRequestHeaders.Add("X-Calculator-Session", server.Page.Fragment[1..]);
        using var page = await browser.GetAsync(server.Page, token);
        Assert.True(page.IsSuccessStatusCode);
        using var assignment = await browser.GetAsync("/calculator/job?after=0", token);
        Assert.True(assignment.Headers.CacheControl?.NoStore);
        var received = await assignment.Content.ReadFromJsonAsync<CalculatorState>(token);
        Assert.Equal(current.Revision, received?.Revision);
        Assert.Equal(_chart.RawBeatmap, received?.Job?.Input.Beatmap);
        using var reply = await browser.PostAsJsonAsync($"/calculator/job/{current.Revision}", Rating(16), token);
        Assert.Equal(HttpStatusCode.NoContent, reply.StatusCode);
        Assert.Equal(16, (await job)?.Msd);
    }

    private static JsonElement Rating(double msd) => JsonSerializer.SerializeToElement(new
    {
        result = new
        {
            msd,
            usedReplay = false,
            practice = new
            {
                msd
            }
        }
    });
}

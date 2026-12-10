using System.Net;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

// The renderer and WASM use one loopback origin. The calculator capability stays
// in the document fragment and request header, where it cannot appear in URLs sent to the server.
internal sealed class LazerCalculatorServer : IAsyncDisposable
{
    private const string SessionHeader = "X-Calculator-Session";
    private readonly WebApplication _app;
    private readonly PhysicalFileProvider _files;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _session = Guid.NewGuid().ToString("N");
    internal static string EngineDirectory => Path.Combine(AppPaths.ResourceDirectory, "Assets", "analyzer-engines", "mania-map-analyser");
    public Uri Page => new(_app.Urls.Single() + "/calculator.html#" + _session);
    public LazerPlayMsdCalculator Calculator { get; } = new();

    public LazerCalculatorServer()
    {
        _files = new(EngineDirectory);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _app = builder.Build();
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".mjs"] = "text/javascript";
        types.Mappings[".wasm"] = "application/wasm";
        _app.UseStaticFiles(new StaticFileOptions { FileProvider = _files, ContentTypeProvider = types });
        _app.MapGet("/calculator/job", GetJobAsync);
        _app.MapPost("/calculator/job/{revision:long}", CompleteJobAsync);
    }

    public Task StartAsync(CancellationToken token) => _app.StartAsync(token);

    private async Task<IResult> GetJobAsync(HttpContext context, long after)
    {
        if (!IsAuthorized(context))
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, _stop.Token);
        // Some WebKit versions time out an HTTP request waiting too long for
        // its first bytes. Resume the long poll without an idle browser timer.
        stop.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            return Results.Json(await Calculator.NextAsync(after, stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return _stop.IsCancellationRequested ? Results.StatusCode(StatusCodes.Status410Gone) : Results.NoContent();
        }
    }

    private async Task<IResult> CompleteJobAsync(HttpContext context, long revision)
    {
        if (!IsAuthorized(context))
        {
            return Results.NotFound();
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.BadRequest();
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, _stop.Token);
        try
        {
            var reply = await context.Request.ReadFromJsonAsync<JsonElement>(stop.Token).ConfigureAwait(false);
            return Calculator.TryComplete(revision, reply) ? Results.NoContent() : Results.Conflict();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return Results.NoContent();
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
    }

    private bool IsAuthorized(HttpContext context) =>
        string.Equals(context.Request.Headers[SessionHeader], _session, StringComparison.Ordinal);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _stop.Dispose();
            _files.Dispose();
        }
    }
}

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

// A separate loopback origin gives the skin normal browser URL resolution for CSS, modules,
// fonts and media, without exposing the source document or the application's data directory.
internal sealed class FolderSkinServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly string _prefix = "/" + Guid.NewGuid().ToString("N") + "/";
    private readonly string _shared;
    private readonly FileExtensionContentTypeProvider _contentTypes = new();
    internal FolderSkin Skin
    {
        get;
    }
    internal Uri IndexUrl => new(_app.Urls.Single() + _prefix + "index.html");

    private FolderSkinServer(FolderSkin skin, string shared)
    {
        Skin = skin;
        _shared = shared;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _app = builder.Build();
        _contentTypes.Mappings[".mjs"] = "text/javascript";
        _contentTypes.Mappings[".wasm"] = "application/wasm";
        _app.Run(ServeAsync);
    }

    internal static async Task<FolderSkinServer> StartAsync(FolderSkin skin, string shared, CancellationToken cancellationToken)
    {
        var server = new FolderSkinServer(skin, shared);
        try
        {
            await server._app.StartAsync(cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ServeAsync(HttpContext context)
    {
        var request = context.Request;
        var path = request.Path.Value ?? string.Empty;
        if (request.Host.Host != "127.0.0.1" || !path.StartsWith(_prefix, StringComparison.Ordinal) ||
            !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var relative = path[_prefix.Length..];
        string? file = relative == ".mania-skin-diagnostics.js"
            ? FolderSkins.FindFile(_shared, "skin-diagnostics.js")
            : FolderSkins.FindFile(Skin.DirectoryPath, relative);
        if (file is null && (relative is "skin-api.js" or "skin-input.js" or "practice-chip.js" or "practice-chip.css" || relative.StartsWith("dan-images/", StringComparison.Ordinal)))
        {
            file = FolderSkins.FindFile(_shared, relative);
        }
        if (file is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (relative == "index.html")
        {
            var html = await File.ReadAllTextAsync(file, context.RequestAborted).ConfigureAwait(false);
            // Preserve the doctype and explicit head before installing the first script.
            var prefix = Regex.Match(html, @"\A(?:\s+|<!--.*?-->|<!doctype\s+[^>]*>|<html\b[^>]*>|<head\b[^>]*>)*",
                RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var instrumented = html.Insert(prefix.Length, "<script src=\".mania-skin-diagnostics.js\"></script>");
            await Results.Content(instrumented, "text/html; charset=utf-8").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }
        var type = _contentTypes.TryGetContentType(file, out var mime) ? mime : "application/octet-stream";
        await Results.File(file, type, enableRangeProcessing: true).ExecuteAsync(context).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }
}

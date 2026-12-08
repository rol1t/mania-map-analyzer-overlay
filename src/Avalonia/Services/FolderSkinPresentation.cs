using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed class FolderSkinPresentation(OverlayPresentationService presentation, FolderSkins library) : IAsyncDisposable
{
    private FolderSkinServer? _server;
    private bool _disposed;
    private string _mountId = string.Empty;
    private TaskCompletionSource<bool> _mounted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task<bool> Ready => _mounted.Task;

    internal bool AcceptStatus(string message)
    {
        if (message == "overlay:skin-ready:" + _mountId)
        {
            _mounted.TrySetResult(true);
            return true;
        }
        if (message == "overlay:skin-failed:" + _mountId)
        {
            _mounted.TrySetResult(false);
            return true;
        }
        return false;
    }

    internal Size InitialSize => _server?.Skin.InitialSize ?? new Size(480, 260);
    internal bool IsSkinFrame(Uri? request) =>
        request is { IsAbsoluteUri: true } && _server is { } server && server.IndexUrl.GetLeftPart(UriPartial.Authority) == request.GetLeftPart(UriPartial.Authority);

    // Called under the presentation gate on the UI thread. Closing the window can interrupt startup.
    internal async Task<PresentationScripts?> BuildAsync(LauncherSettings settings, bool overlayMode, long layoutId,
        Size? limit, bool useManiaTracker, CancellationToken cancellationToken)
    {
        var selected = library.Find(settings.OverlayPresetId ?? string.Empty) ??
            BuiltInSkinFolders.ForLayout(BuiltInSkinFolders.ResolveId(settings), BuiltInSkinFolders.Root);
        if (_server is { } old && old.Skin != selected)
        {
            _server = null;
            await old.DisposeAsync();
        }
        if (_disposed)
        {
            return null;
        }
        if (_server is null)
        {
            var runtime = Path.Combine(AppPaths.ResourceDirectory, "Assets", "overlay", "runtime");
            var server = await FolderSkinServer.StartAsync(selected, runtime, cancellationToken);
            if (_disposed)
            {
                await server.DisposeAsync();
                return null;
            }
            _server = server;
        }
        _mountId = Guid.NewGuid().ToString("N");
        _mounted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return presentation.BuildFolderSkin(settings, selected, _server.IndexUrl, overlayMode, layoutId, limit, useManiaTracker, _mountId);
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        var server = _server;
        _server = null;
        return server?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}

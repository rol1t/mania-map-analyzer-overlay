using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Controls;

internal sealed class WidgetWebView : NativeWebView
{
    private static int _nextId;
    private readonly HashSet<Task> _scripts = [];
    internal int InstanceId { get; } = Interlocked.Increment(ref _nextId);
    internal int AdapterGeneration
    {
        get; private set;
    }

    public WidgetWebView()
    {
        AppLogger.Debug("WebView lifecycle", $"View {InstanceId} created.");
        AdapterCreated += (_, _) =>
        {
            AdapterGeneration++;
            AppLogger.Debug("WebView lifecycle", $"View {InstanceId} adapter {AdapterGeneration} attached.");
        };
        AdapterDestroyed += (_, _) =>
            AppLogger.Debug("WebView lifecycle", $"View {InstanceId} adapter {AdapterGeneration} detached.");
        if (OperatingSystem.IsWindows())
        {
            Focusable = false;
        }
    }

    internal async Task<string?> RunScriptAsync(string script)
    {
        Dispatcher.UIThread.VerifyAccess();
        var task = InvokeScript(script);
        _scripts.Add(task);
        try
        {
            return await task;
        }
        finally
        {
            _scripts.Remove(task);
        }
    }

    internal async Task DrainScriptsAsync(TimeSpan timeout)
    {
        Dispatcher.UIThread.VerifyAccess();
        try
        {
            await Task.WhenAll(_scripts).WaitAsync(timeout);
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Draining WebView scripts", $"View {InstanceId}: {exception.GetType().Name}.");
        }
    }

    internal void Retire()
    {
        Dispatcher.UIThread.VerifyAccess();
        AppLogger.Debug("WebView lifecycle", $"View {InstanceId} retired.");
    }

    protected override Type StyleKeyOverride => typeof(NativeWebView);

    // Window activation and routed focus events can reach a non-focusable WebView.
    // These Windows surfaces only use pointer input. Forwarding focus to WebView2
    // during that transition can throw in ICoreWebView2Controller.MoveFocus.
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        if (!OperatingSystem.IsWindows())
        {
            base.OnGotFocus(e);
        }
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        if (!OperatingSystem.IsWindows())
        {
            base.OnLostFocus(e);
        }
    }
}

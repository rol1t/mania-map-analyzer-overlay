using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using ManiaMapAnalyzerOverlay.Avalonia.Controls;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class WindowsWidgetFocusTests
{
    [Fact]
    public void ActivatingAndDeactivatingWindowDoesNotForwardFocusToUnavailableController()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var widget = new WidgetWebView();
        var webView = typeof(NativeWebView);
        // Avalonia exposes neither its controller factory nor its focus adapter publicly.
        // Attach a failing controller without needing a visible window or an Edge installation.
        var controllerType = webView.Assembly.GetType("Avalonia.Controls.INativeWebViewControlImpl", true)!;
        var focusType = webView.Assembly.GetType("Avalonia.Controls.IWebViewAdapterWithFocus", true)!;
        var controller = DispatchProxy.Create(controllerType, typeof(AdapterProxy));
        ((AdapterProxy)controller).Adapter = DispatchProxy.Create(focusType, typeof(AdapterProxy));
        var host = webView.GetField("_controlHostImplTcs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(widget)!;
        host.GetType().GetMethod("SetResult")!.Invoke(host, [controller]);

        Assert.False(widget.Focusable);
        Assert.True(widget.IsHitTestVisible);
        widget.RaiseEvent(new FocusChangedEventArgs(InputElement.GotFocusEvent) { NewFocusedElement = widget });
        widget.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = widget });
    }

    public class AdapterProxy : DispatchProxy
    {
        internal object? Adapter
        {
            get; set;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "TryGetAdapter" => Adapter,
            "Focus" or "ResignFocus" => throw new ArgumentException("WebView2 focus controller is unavailable."),
            _ => null
        };
    }
}

using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class WebView2DispatcherRecoveryTests
{
    [Theory]
    [InlineData(unchecked((int)0x8007139F), true, true)]
    [InlineData(unchecked((int)0x8007139F), false, false)]
    [InlineData(unchecked((int)0x80070005), true, false)]
    public void OnlyHandlesTheKnownCompositionResizeRejection(int hresult, bool resizeStack, bool expected)
    {
        var exception = new COMException("fixture", hresult);
        ExceptionDispatchInfo.SetRemoteStackTrace(exception, resizeStack
            ? "at Generated.ICoreWebView2CompositionController.GetRootVisualTarget()\n" +
                "at Avalonia.Controls.Win.WebView2.WebView2CompAdapter.SizeChangedCore(PixelSize size)"
            : "at Application.OtherNativeOperation()");

        Assert.Equal(expected, AppDiagnostics.IsWebView2ResizeRejection(exception));
    }
}

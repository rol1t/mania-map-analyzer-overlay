using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal static class WindowsWidgetPngCapture
{
    // ICoreWebView2::CallDevToolsProtocolMethod in the base WebView2 SDK interface.
    private const int CaptureCommandSlot = 36;
    private const int MaxCaptureSize = 4096;
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    [SupportedOSPlatform("windows")]
    public static bool IsAvailable(NativeWebView browser) =>
        browser.TryGetPlatformHandle() is IWindowsWebView2PlatformHandle handle && handle.CoreWebView2 != IntPtr.Zero;

    [SupportedOSPlatform("windows")]
    public static async Task<byte[]> CaptureAsync(NativeWebView browser)
    {
        var bounds = await browser.InvokeScript("""
            (() => {
                const card = document.querySelector('[data-overlay-host-root]');
                if (!card || card.getAttribute('aria-busy') === 'true') return null;
                const bounds = card.getBoundingClientRect();
                return { x: bounds.left + window.scrollX, y: bounds.top + window.scrollY,
                    width: bounds.width, height: bounds.height };
            })()
            """);
        var clip = ReadClip(bounds);
        if (browser.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle handle || handle.CoreWebView2 == IntPtr.Zero)
        {
            throw new InvalidOperationException("The WebView2 capture surface is unavailable.");
        }

        var parameters = JsonSerializer.Serialize(new
        {
            format = "png",
            fromSurface = true,
            captureBeyondViewport = true,
            clip
        }, _jsonOptions);
        var completion = new CaptureCompletion();
        var callback = Marshal.GetComInterfaceForObject(completion, typeof(IWidgetCaptureCompletedHandler));
        try
        {
            var webView = handle.CoreWebView2;
            var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(webView), CaptureCommandSlot * IntPtr.Size);
            var capture = Marshal.GetDelegateForFunctionPointer<CallDevToolsProtocolMethod>(method);
            Marshal.ThrowExceptionForHR(capture(webView, "Page.captureScreenshot", parameters, callback));
        }
        finally
        {
            Marshal.Release(callback);
        }

        var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var result = JsonDocument.Parse(response);
        if (!result.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("WebView2 returned no screenshot data.");
        }

        byte[] png = data.GetBytesFromBase64();
        if (!png.AsSpan().StartsWith(PngSignature))
        {
            throw new InvalidDataException("WebView2 returned an invalid PNG screenshot.");
        }

        return png;
    }

    internal static CaptureClip ReadClip(string? bounds)
    {
        using var document = JsonDocument.Parse(bounds ?? "null");
        var rectangle = document.RootElement;
        if (rectangle.ValueKind != JsonValueKind.Object ||
            !rectangle.GetProperty("x").TryGetDouble(out var x) || !double.IsFinite(x) ||
            !rectangle.GetProperty("y").TryGetDouble(out var y) || !double.IsFinite(y) ||
            !rectangle.GetProperty("width").TryGetDouble(out var width) || width is <= 0 or > MaxCaptureSize ||
            !rectangle.GetProperty("height").TryGetDouble(out var height) || height is <= 0 or > MaxCaptureSize)
        {
            throw new InvalidOperationException("The widget is not ready for PNG export.");
        }

        var left = Math.Max(0, Math.Floor(x));
        var top = Math.Max(0, Math.Floor(y));
        var clippedWidth = Math.Ceiling(x + width) - left;
        var clippedHeight = Math.Ceiling(y + height) - top;
        if (clippedWidth <= 0 || clippedHeight <= 0)
        {
            throw new InvalidOperationException("The widget capture area is outside the page.");
        }

        return new(left, top, clippedWidth, clippedHeight);
    }

    internal sealed record CaptureClip(double X, double Y, double Width, double Height)
    {
        public int Scale => 1;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int CallDevToolsProtocolMethod(IntPtr webView, string method, string parameters, IntPtr callback);

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class CaptureCompletion : IWidgetCaptureCompletedHandler
    {
        private readonly TaskCompletionSource<string> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> Task => _result.Task;

        public int Invoke(int errorCode, string? result)
        {
            if (errorCode < 0)
            {
                _result.TrySetException(new COMException("WebView2 PNG capture failed.", errorCode));
            }
            else
            {
                _result.TrySetResult(result ?? "{}");
            }

            return 0;
        }
    }
}

// The WebView2 completion contract takes ownership of its own callback reference.
[ComVisible(true)]
[Guid("5C4889F0-5EF6-4C5A-952C-D8F1B92D0574")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IWidgetCaptureCompletedHandler
{
    [PreserveSig]
    int Invoke(int errorCode, [MarshalAs(UnmanagedType.LPWStr)] string? result);
}

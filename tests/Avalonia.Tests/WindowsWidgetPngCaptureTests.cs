using System.Reflection;
using System.Runtime.InteropServices;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class WindowsWidgetPngCaptureTests
{
    [Fact]
    public void UsesFullCardBoundsEvenIfTheCardIsLargerThanThePreview()
    {
        var clip = WindowsWidgetPngCapture.ReadClip("""{"x":-4.25,"y":18.25,"width":1080,"height":688}""");

        Assert.Equal(0, clip.X);
        Assert.Equal(18, clip.Y);
        Assert.Equal(1076, clip.Width);
        Assert.Equal(689, clip.Height);
        Assert.Throws<InvalidOperationException>(() => WindowsWidgetPngCapture.ReadClip("null"));
    }

    [Fact]
    public async Task WebView2CanReturnDataThroughTheNativeCallbackContract()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var callbackType = typeof(WindowsWidgetPngCapture).GetNestedType("CaptureCompletion", BindingFlags.NonPublic)!;
        var handler = Activator.CreateInstance(callbackType)!;
        var pointer = Marshal.GetComInterfaceForObject(handler, typeof(IWidgetCaptureCompletedHandler));
        try
        {
            var invokeSlot = Marshal.ReadIntPtr(Marshal.ReadIntPtr(pointer), 3 * IntPtr.Size);
            var invoke = Marshal.GetDelegateForFunctionPointer<NativeCallback>(invokeSlot);
            const string result = """{"data":"sample"}""";

            Assert.Equal(0, invoke(pointer, 0, result));
            var response = (Task<string>)callbackType.GetProperty("Task")!.GetValue(handler)!;
            Assert.Equal(result, await response.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int NativeCallback(IntPtr callback, int errorCode, string result);
}

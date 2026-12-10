using System.Runtime.InteropServices;
using Avalonia.Controls;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class MacWebViewGeometryTests
{
    [Theory]
    [InlineData("CGRect", 32)]
    [InlineData("CGSize", 16)]
    public void AppleWebViewUses64BitCGFloatLayout(string structureName, int expectedSize)
    {
        // These layouts are used in native calls on both macOS architectures. Validate
        // the actual dependency's library even when the test host has no WebKit.
        var type = typeof(NativeWebView).Assembly.GetType(
            $"Avalonia.Controls.Macios.Interop.{structureName}", throwOnError: true)!;

        Assert.Equal(expectedSize, Marshal.SizeOf(type));
    }
}

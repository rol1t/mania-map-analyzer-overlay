using System;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class OffscreenWebViewFrameObserverTests
{
    [Fact]
    public void CompositionAdapterHeartbeatIsObservedUntilDetached()
    {
        var frames = 0;
        var adapter = new FakeCompositionAdapter();
        using var observer = new OffscreenWebViewFrameObserver(() => frames++);

        Assert.True(observer.Attach(adapter));
        observer.RequestNextFrame();
        Assert.Equal(1, adapter.Requests);
        Assert.Equal(0, frames);
        adapter.RaiseDrawRequested();
        Assert.Equal(1, frames);

        observer.Detach(adapter);
        observer.RequestNextFrame();
        Assert.Equal(1, adapter.Requests);
        adapter.RaiseDrawRequested();
        Assert.Equal(1, frames);
    }

    [Fact]
    public void OrdinaryChildWindowAdapterIsIgnored()
    {
        var adapter = new FakeChildWindowAdapter();
        using var observer = new OffscreenWebViewFrameObserver(
            () => throw new InvalidOperationException("must not observe HWND frames"));

        Assert.False(observer.Attach(adapter));
        Assert.False(observer.IsAttached);
    }

    [Fact]
    public void PackagedWebView2AdapterExposesItsNativeFrameContinuation()
    {
        var adapter = typeof(NativeWebView).Assembly.GetType("Avalonia.Controls.Win.WebView2.WebView2CompAdapter", throwOnError: true)!;
        var loop = adapter.GetField("_commitAsyncLoopHandler", BindingFlags.NonPublic | BindingFlags.Instance);
        var continuation = loop?.FieldType.GetMethod("RegisterNext", Type.EmptyTypes);
        Assert.NotNull(continuation);
        Assert.Equal(typeof(void), continuation.ReturnType);
    }

    private sealed class FakeCompositionAdapter : IPlatformHandle
    {
        private readonly FrameLoop _commitAsyncLoopHandler = new();
        public int Requests => _commitAsyncLoopHandler.Requests;
        public IntPtr Handle => new(1);
        public string HandleDescriptor => "Windows.UI.Composition.ContainerVisual";
        public event Action? DrawRequested;

        public void RaiseDrawRequested() => DrawRequested?.Invoke();
    }

    private sealed class FrameLoop
    {
        public int Requests
        {
            get; private set;
        }
        public void RegisterNext() => Requests++;
    }

    private sealed class FakeChildWindowAdapter : IPlatformHandle
    {
        public IntPtr Handle => new(2);
        public string HandleDescriptor => "HWND";
    }
}

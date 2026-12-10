using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class WidgetDocumentTests
{
    [Fact]
    public void NavigationAndScriptsBelongToTheExactDocument()
    {
        var previous = new WidgetDocument(1);
        var current = new WidgetDocument(2);

        Assert.False(current.CanComplete(previous.Address));
        Assert.True(current.CanComplete(current.Address));
        Assert.True(current.CanComplete(new Uri("about:blank")));
        Assert.True(current.CanComplete(null));
        Assert.NotEqual(previous.Stamp("<html></html>"), current.Stamp("<html></html>"));
        Assert.Contains(current.Address.Segments[^1], current.ReadyProbe);
        Assert.Contains("document.readyState === 'complete'", current.ReadyProbe);

        var script = current.Guard("window.render();");
        Assert.Contains(current.Address.Segments[^1], script);
        Assert.DoesNotContain(previous.Address.Segments[^1], script);
        Assert.Contains("window.render();", script);
        Assert.Null(current.ReadMessage($"overlay:document:{previous.Address.Segments[^1]}:overlay:native-drag"));
        Assert.Equal("overlay:native-drag", current.ReadMessage($"overlay:document:{current.Address.Segments[^1]}:overlay:native-drag"));
    }
}

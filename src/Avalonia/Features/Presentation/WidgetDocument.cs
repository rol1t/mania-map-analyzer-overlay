namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;

internal sealed class WidgetDocument(long generation)
{
    private const string Origin = "http://tracker-overlay.invalid/";

    internal long Generation { get; } = generation;
    internal Uri Address { get; } = new(Origin + Guid.NewGuid().ToString("N"));

    internal string Stamp(string html) => html.Replace("<html>",
        $"<html data-mania-document=\"{Address.Segments[^1]}\">", StringComparison.Ordinal);

    // WebView2 and WebKit report different URLs for in-memory HTML, sometimes no URL at all.
    // When the URL carries our generation, reject a callback from an earlier navigation.
    internal bool CanComplete(Uri? request) => request is null || !request.IsAbsoluteUri ||
        request.Host != Address.Host || request == Address;

    internal string ReadyProbe => $"String({Match} && document.readyState === 'complete')";

    internal string Guard(string script) => $"(() => {{ if ({Match}) {{\n{script}\n}} }})()";

    internal string? ReadMessage(string? message)
    {
        var prefix = $"overlay:document:{Address.Segments[^1]}:";
        return message?.StartsWith(prefix, StringComparison.Ordinal) == true ? message[prefix.Length..] : null;
    }

    private string Match => $"document.documentElement?.dataset.maniaDocument === '{Address.Segments[^1]}'";
}

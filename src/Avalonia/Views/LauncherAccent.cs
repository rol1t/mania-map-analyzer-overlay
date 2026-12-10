using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed record LauncherAccent(string Id, Color Color)
{
    public IBrush Swatch { get; } = new SolidColorBrush(Color);
    public string Label { get; } = UiText.Get("launcher.accent_" + Id);

    internal static IReadOnlyList<LauncherAccent> Choices =>
    [
        new("rose", Color.Parse("#EFB3CE")), new("lavender", Color.Parse("#C3B6E4")),
        new("sage", Color.Parse("#AAC7B5")), new("blue", Color.Parse("#AAC3DA")),
        new("apricot", Color.Parse("#E3B998"))
    ];

    internal static LauncherAccent Resolve(string? id)
    {
        var choices = Choices;
        return choices.FirstOrDefault(a => a.Id == id) ?? choices[0];
    }

    internal void Apply()
    {
        var app = global::Avalonia.Application.Current!;
        var palette = app.Styles.OfType<FluentTheme>().Single().Palettes[ThemeVariant.Dark];
        palette.Accent = Color;
        app.Resources["GraphiteAccentColor"] = Color;
        app.Resources["GraphiteAccent"] = Swatch;
    }
}

using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal sealed record OsuDataLocations(string? Stable, string? Lazer)
{
    internal bool Available => Stable is not null || Lazer is not null;

    internal static OsuDataLocations Resolve(IEnumerable<string> folders)
    {
        var custom = folders.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
        return new(custom.FirstOrDefault(IsStable) ?? LocalGames.Root(LocalGame.Stable),
            custom.FirstOrDefault(IsLazer) ?? LocalGames.Root(LocalGame.Lazer));
    }

    internal static bool IsStable(string path) => File.Exists(Path.Combine(path, "osu!.db"));
    internal static bool IsLazer(string path) => File.Exists(Path.Combine(path, "client.realm"));
    internal string[] Paths => new[] { Stable, Lazer }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal LazerLibrary? OpenLazer() => Lazer is null ? null : new(Lazer, useExactStorage: true);
}

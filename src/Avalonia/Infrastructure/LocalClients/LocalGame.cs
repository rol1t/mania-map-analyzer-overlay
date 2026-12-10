using System.Security.Cryptography;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;

namespace ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

internal enum LocalGame
{
    Lazer, Stable, Etterna
}

internal enum LocalLibrary
{
    OsuMania, Etterna
}

internal static class LocalGames
{
    internal static LocalLibrary LibraryFromSetting(string? value) =>
        string.Equals(value, "Etterna", StringComparison.OrdinalIgnoreCase) ? LocalLibrary.Etterna : LocalLibrary.OsuMania;

    internal static bool Includes(this LocalLibrary library, string? source) => library == LocalLibrary.Etterna
        ? string.Equals(source, "etterna", StringComparison.OrdinalIgnoreCase)
        : string.IsNullOrEmpty(source) || string.Equals(source, "lazer", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(source, "stable", StringComparison.OrdinalIgnoreCase);

    internal static string Name(LocalLibrary library) => library == LocalLibrary.Etterna ? "Etterna" : "osu!mania";
    internal static string Name(LocalGame game) => game switch { LocalGame.Stable => "osu!stable", LocalGame.Etterna => "Etterna", _ => "osu!lazer" };
    internal static string? Root(LocalGame game)
    {
        var stableRoot = game == LocalGame.Stable ? WindowsStableWindow.Read(Environment.GetEnvironmentVariable("MMA_STABLE_ROOT"))?.Root : null;
        return Root(game, stableRoot);
    }

    internal static string? Root(LocalGame game, string? runningStableRoot)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var program = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var drive = Path.GetPathRoot(local) ?? "/";
        string?[] paths = game switch
        {
            LocalGame.Stable => [Environment.GetEnvironmentVariable("MMA_STABLE_ROOT"), runningStableRoot, Path.Combine(local,"osu!"), Path.Combine(drive,"Games","osu!"),
                Path.Combine(home,"Library","Application Support","osu!","drive_c","osu!")],
            LocalGame.Etterna => [Environment.GetEnvironmentVariable("MMA_ETTERNA_ROOT"), Path.Combine(drive,"Games","Etterna"), Path.Combine(program,"Etterna"),
                Path.Combine(home,"Library","Application Support","Etterna"), Path.Combine(home,".etterna")],
            _ => [Path.GetDirectoryName(LazerLocalReplays.ResolveFilesDirectory(LazerLocalReplays.DefaultStorage()))]
        };
        var file = game switch
        {
            LocalGame.Stable => "osu!.db",
            LocalGame.Etterna => Path.Combine("Cache", "cache.db"),
            _ => "client.realm"
        };
        return paths.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, file)));
    }
    internal static Guid ArchiveId(string id) => new(SHA256.HashData(Encoding.UTF8.GetBytes(id)).AsSpan(0, 16));
}

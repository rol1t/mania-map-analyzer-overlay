using System.Text.Json;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed class CustomWidgetSkins(string directory)
{
    // Re-enable both the editor and saved CSS rendering here when custom skins return.
    internal static bool IsEnabled => false;

    internal const int MaxNameLength = 80;
    internal const int MaxCssLength = 128 * 1024;
    private const string Prefix = "custom-";
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public CustomWidgetSkins() : this(Path.Combine(AppPaths.DataDirectory, "custom-skins"))
    {
    }

    internal static bool IsValidName(string? name) =>
        name?.Trim() is { Length: > 0 and <= MaxNameLength } trimmed && !trimmed.Any(char.IsControl);

    internal static bool IsValidCss(string? css) =>
        !string.IsNullOrWhiteSpace(css) && css.Length <= MaxCssLength;

    internal IReadOnlyList<CustomWidgetSkin> List()
    {
        try
        {
            return Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, $"{Prefix}*.json")
                    .Select(path => Read(Path.GetFileNameWithoutExtension(path)))
                    .OfType<CustomWidgetSkin>()
                    .OrderBy(skin => skin.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray()
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Listing custom widget skins", exception.Message, exception);
            return [];
        }
    }

    internal CustomWidgetSkin? Read(string? id)
    {
        if (id is null || GetSkinPath(id) is not { } path)
        {
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }

            // JSON can escape each character as six ASCII bytes.
            if (info.Length > 6 * (MaxCssLength + MaxNameLength) + 256 ||
                JsonSerializer.Deserialize<StoredSkin>(File.ReadAllText(path), _jsonOptions) is not { } skin ||
                !IsValidName(skin.Name) || !IsValidCss(skin.Css))
            {
                throw new InvalidDataException("The skin needs a name and a valid-sized stylesheet.");
            }

            return new CustomWidgetSkin(id, skin.Name, skin.Css);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            AppLogger.Warning("Reading a custom widget skin", exception.Message, exception);
            return null;
        }
    }

    internal void Delete(string id) => File.Delete(GetSkinPath(id) ??
        throw new ArgumentException("Only a custom skin can be deleted.", nameof(id)));

    private string? GetSkinPath(string id) =>
        id.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParseExact(id.AsSpan(Prefix.Length), "N", out _)
            ? Path.Combine(directory, $"{id}.json")
            : null;

    internal async Task<CustomWidgetSkin> CreateAsync(string name, string css)
    {
        if (!IsValidName(name) || !IsValidCss(css))
        {
            throw new ArgumentException("A custom skin needs a name and a valid-sized stylesheet.");
        }

        name = name.Trim();
        var id = $"{Prefix}{Guid.NewGuid():N}";
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{id}.json");
        var temporaryPath = path + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(new StoredSkin(name, css), _jsonOptions))
                .ConfigureAwait(false);
            File.Move(temporaryPath, path);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warning("Cleaning up a custom widget skin file", exception.Message, exception);
            }
        }

        return new CustomWidgetSkin(id, name, css);
    }

    private sealed record StoredSkin(string Name, string Css);
}

internal sealed record CustomWidgetSkin(string Id, string Name, string Css);

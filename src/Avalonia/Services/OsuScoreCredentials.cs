using System.Globalization;
using System.Text.Json;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed class OsuScoreCredentials(int userId, int clientId, string clientSecret)
{
    private const string WindowsTarget = "Mania Map Analyzer Overlay/osu! API";
    private const string MacService = "com.github.rol1t.maniamapanalyzeroverlay.osu-api";

    public int UserId { get; } = userId;
    public int ClientId { get; } = clientId;
    public string ClientSecret { get; } = clientSecret;

    public static OsuScoreCredentials? Parse(string? user, string? client, string? secret) =>
        int.TryParse(user, NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId) && userId > 0 &&
        int.TryParse(client, NumberStyles.Integer, CultureInfo.InvariantCulture, out var clientId) && clientId > 0 &&
        secret?.Trim() is { Length: > 0 and <= 256 } key && key.All(character => character is >= '!' and <= '~')
            ? new(userId, clientId, key) : null;

    public static OsuScoreCredentials? Read()
    {
        try
        {
            var value = OperatingSystem.IsWindows() ? WindowsCredentialStore.Read(WindowsTarget)
                : OperatingSystem.IsMacOS() ? MacManiaTrackerKeychain.Read(MacService) : null;
            return value is null ? null : JsonSerializer.Deserialize<OsuScoreCredentials>(value);
        }
        catch (Exception exception) when (ManiaTrackerApiKey.IsStorageError(exception) || exception is JsonException)
        {
            AppLogger.Warning("Reading osu! API credentials", "Could not read the system credential store.");
            return null;
        }
    }

    public void Save()
    {
        var value = JsonSerializer.Serialize(this);
        if (OperatingSystem.IsWindows())
        {
            WindowsCredentialStore.Save(WindowsTarget, value);
        }
        else if (OperatingSystem.IsMacOS())
        {
            MacManiaTrackerKeychain.Save(value, MacService);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

/// <summary>
/// Checks for launcher releases and prepares launcher updates.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string LauncherRepository = "rol1t/mania-map-analyzer-overlay";
    private static string ProductVersion =>
        typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(UpdateService).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";

    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private readonly GitHubReleaseClient _releaseClient;
    private bool _disposed;

    public UpdateService()
        : this(new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
    {
    }

    internal UpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ManiaMapAnalyzerOverlay", ProductVersion));
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _releaseClient = new GitHubReleaseClient(_httpClient, _jsonOptions);
    }

    public bool SupportsSelfUpdate => OperatingSystem.IsWindows();
    public async Task<UpdateResult> CheckLauncherAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var result = new UpdateResult { Success = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var launcherVersion = GetCurrentLauncherVersion();
        result.InstalledLauncherVersion = launcherVersion.ToString();

        // A rate-limited launcher endpoint must never prevent already-installed
        // components from starting.
        try
        {
            var launcherRelease = await _releaseClient.GetLatestAsync(LauncherRepository, timeout.Token);
            var latestLauncherVersion = ParseVersion(launcherRelease.TagName);
            result.LatestLauncherVersion = latestLauncherVersion.ToString();
            result.LauncherUpdateAvailable = latestLauncherVersion > launcherVersion;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            (IsRecoverableNetworkError(exception) || exception is JsonException or InvalidDataException))
        {
            AppLogger.Warning("Checking launcher release", "The launcher release check failed.", exception);
            result.Warning = "update.warning_launcher";
        }
        return result;
    }

    /// <summary>Starts a helper which waits for this process and applies a launcher update.</summary>
    public bool StartSelfUpdate()
    {
        // Windows release archives can currently be replaced safely by the
        // helper. Linux and macOS packages are replaced manually.
        if (!SupportsSelfUpdate)
        {
            return false;
        }

        var updaterExecutable = RuntimeAssetDeployment.EnsureUpdaterExecutable();
        if (string.IsNullOrWhiteSpace(updaterExecutable) || !File.Exists(updaterExecutable))
        {
            return false;
        }

        try
        {
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = updaterExecutable,
                Arguments = "--pid " + Environment.ProcessId + " --install-dir " + Quote(AppPaths.BaseDirectory),
                WorkingDirectory = Path.GetDirectoryName(updaterExecutable),
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return process is not null;
        }
        catch (Exception exception)
        {
            AppLogger.Error("Starting launcher update", exception);
            return false;
        }
    }

    private static Version GetCurrentLauncherVersion() => ParseVersion(Assembly.GetExecutingAssembly().GetName().Version?.ToString());

    private static Version ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new Version(0, 0, 0, 0);
        }

        var normalized = value.Trim().TrimStart('v', 'V');
        return Version.TryParse(normalized, out var version) ? version : new Version(0, 0, 0, 0);
    }

    private static bool IsRecoverableNetworkError(Exception exception) => exception is HttpRequestException or TaskCanceledException or IOException;

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(UpdateService));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }
}

public sealed class UpdateResult
{
    public bool Success
    {
        get; set;
    }
    public string? Warning
    {
        get; set;
    }
    public bool LauncherUpdateAvailable
    {
        get; set;
    }
    public string? LatestLauncherVersion
    {
        get; set;
    }
    public string InstalledLauncherVersion { get; set; } = "";
}

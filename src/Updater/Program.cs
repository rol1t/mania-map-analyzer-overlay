using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ManiaMapAnalyzerOverlay.Updater;

internal static class Program
{
    private const string Repository = "rol1t/mania-map-analyzer-overlay";
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private static string ProductVersion =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(Program).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            if (!options.TryGetValue("pid", out var pidText) || !int.TryParse(pidText, out var pid) ||
                !options.TryGetValue("install-dir", out var installDirectory))
            {
                return 2;
            }

            await WaitForProcessAsync(pid);
            var release = await GetLatestReleaseAsync();
            var assetSuffix = OperatingSystem.IsWindows() ? "-win-x64.zip" : "-linux-x64.tar.gz";
            var asset = release.Assets.SingleOrDefault(a =>
                a.Name.StartsWith("Mania-Map-Analyzer-Overlay-", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(assetSuffix, StringComparison.OrdinalIgnoreCase));
            if (asset is null)
            {
                throw new InvalidOperationException("No launcher archive was found in the latest release.");
            }

            var temporaryRoot = Path.Combine(Path.GetTempPath(), "ManiaMapAnalyzerOverlayUpdater-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temporaryRoot);
                var archivePath = Path.Combine(temporaryRoot, "release.zip");
                await DownloadAsync(asset, archivePath);
                var extractPath = Path.Combine(temporaryRoot, "release");
                if (!OperatingSystem.IsWindows())
                {
                    throw new PlatformNotSupportedException("Automatic launcher updates are not enabled for this package format yet.");
                }

                ZipFile.ExtractToDirectory(archivePath, extractPath, overwriteFiles: true);
                var payloadExecutables = Directory.EnumerateFiles(extractPath, GetLauncherExecutableName(), SearchOption.AllDirectories).ToArray();
                if (payloadExecutables.Length != 1)
                {
                    throw new InvalidOperationException("The launcher archive does not contain a unique executable.");
                }

                var targetLauncher = Path.Combine(installDirectory, GetLauncherExecutableName());
                var payloadVersion = ParseVersion(FileVersionInfo.GetVersionInfo(payloadExecutables[0]).FileVersion);
                var installedVersion = File.Exists(targetLauncher)
                    ? ParseVersion(FileVersionInfo.GetVersionInfo(targetLauncher).FileVersion)
                    : new Version(0, 0, 0, 0);
                if (payloadVersion <= installedVersion)
                {
                    return 0;
                }

                InstallLauncher(payloadExecutables[0], targetLauncher, () =>
                {
                    using var launched = Process.Start(new ProcessStartInfo
                    {
                        FileName = targetLauncher,
                        WorkingDirectory = installDirectory,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }) ?? throw new InvalidOperationException("The updated launcher could not be started.");
                });
            }
            finally
            {
                TryDeleteDirectory(temporaryRoot);
            }
            return 0;
        }
        catch (Exception exception)
        {
            UpdaterLogger.Error("Self-update", exception);
            UpdaterLogger.ShowError(
                "Mania Map Analyzer Overlay could not be updated.\n\n" +
                exception.Message + "\n\nDetails were written to:\n" + UpdaterLogger.LogPath);
            return 1;
        }
    }

    private static async Task<GitHubRelease> GetLatestReleaseAsync()
    {
        using var client = CreateHttpClient();
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync();
        return await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, _jsonOptions)
            ?? throw new InvalidOperationException("The launcher release response was empty.");
    }

    private static async Task DownloadAsync(GitHubAsset asset, string destination)
    {
        using var client = CreateHttpClient();
        using var response = await client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync();
        await SaveVerifiedArchiveAsync(input, destination, asset.Digest);
    }

    internal static async Task SaveVerifiedArchiveAsync(Stream input, string destination, string? digest)
    {
        await using (var output = File.Create(destination))
        {
            await input.CopyToAsync(output);
        }
        if (new FileInfo(destination).Length == 0)
        {
            throw new InvalidOperationException("The launcher archive is empty.");
        }

        if (string.IsNullOrWhiteSpace(digest) ||
            !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("GitHub did not provide a SHA-256 digest for the launcher archive.");
        }

        await using var hashStream = File.OpenRead(destination);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(hashStream));
        if (!string.Equals(actual, digest["sha256:".Length..], StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The launcher archive failed its SHA-256 integrity check.");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ManiaMapAnalyzerOverlay.Updater", ProductVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static async Task WaitForProcessAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        }
        catch (ArgumentException exception)
        {
            UpdaterLogger.Warning("Waiting for launcher", "The launcher process no longer exists.", exception);
        }
        catch (InvalidOperationException exception)
        {
            UpdaterLogger.Warning("Waiting for launcher", "The launcher process could not be inspected.", exception);
        }
        catch (TimeoutException exception)
        {
            throw new InvalidOperationException("The launcher did not close in time.", exception);
        }
    }

    internal static void InstallLauncher(string source, string target, Action start)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backup = staged + ".bak";
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }

            using (var verifiedPayload = File.OpenRead(source))
            using (var installedCopy = File.OpenRead(staged))
            {
                if (!SHA256.HashData(verifiedPayload).AsSpan().SequenceEqual(SHA256.HashData(installedCopy)))
                {
                    throw new IOException("The staged launcher differs from the verified release.");
                }
            }

            var replacing = File.Exists(target);
            if (replacing)
            {
                File.Replace(staged, target, backup);
            }
            else
            {
                File.Move(staged, target);
            }

            try
            {
                start();
            }
            catch
            {
                if (replacing)
                {
                    File.Replace(backup, target, null);
                }
                else
                {
                    File.Delete(target);
                }
                throw;
            }
            TryDeleteFile(backup);
        }
        finally
        {
            TryDeleteFile(staged);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdaterLogger.Warning("Cleaning update file", path, exception);
        }
    }

    private static Dictionary<string, string> ParseArguments(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            options[args[i][2..]] = args[++i];
        }
        return options;
    }

    private static Version ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new Version(0, 0, 0, 0);
        }

        return Version.TryParse(value.Trim().TrimStart('v', 'V'), out var version)
            ? version : new Version(0, 0, 0, 0);
    }

    private static string GetLauncherExecutableName() => OperatingSystem.IsWindows()
        ? "Mania Map Analyzer Overlay.exe"
        : "Mania Map Analyzer Overlay";

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) { UpdaterLogger.Warning($"Cleaning updater directory '{path}'", "Cleanup failed.", exception); }
    }

    private static class UpdaterLogger
    {
        private static readonly object _sync = new();

        public static string LogPath
        {
            get
            {
                var root = OperatingSystem.IsWindows()
                    ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                    : Environment.GetEnvironmentVariable("XDG_DATA_HOME") ??
                      Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
                return Path.Combine(root, "ManiaMapAnalyzerOverlay", "application.log");
            }
        }

        public static void Error(string operation, Exception exception) => Write("ERROR", operation, exception.ToString());

        public static void Warning(string operation, string message, Exception exception) =>
            Write("WARN", operation, message + Environment.NewLine + exception);

        public static void ShowError(string message)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                MessageBox(IntPtr.Zero, message, "Mania Map Analyzer Overlay", 0x10);
            }
            catch (Exception exception) { Write("ERROR", "Showing updater error", "The error dialog could not be displayed." + Environment.NewLine + exception); }
        }

        private static void Write(string level, string operation, string message)
        {
            var line = $"[{DateTimeOffset.Now:O}] [{level}] [{operation}] {message}{Environment.NewLine}{Environment.NewLine}";
            try
            {
                lock (_sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                    File.AppendAllText(LogPath, line);
                }
            }
            catch (Exception loggingException)
            {
                // There is no reliable UI or file sink left if the updater cannot
                // write its own diagnostics. The primary failure is already shown.
                Debug.WriteLine($"Updater logging failed: {loggingException}");
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
    }

    private sealed class GitHubRelease
    {
        [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; set; } = new();
    }

    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("browser_download_url")] public string DownloadUrl { get; set; } = "";
        [JsonPropertyName("digest")]
        public string? Digest
        {
            get; set;
        }
    }
}

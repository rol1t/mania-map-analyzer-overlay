using System.Net;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class UpdateServicePlatformTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ManiaMapAnalyzerOverlay.Tests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingServerIsProbedBeforeNativePackageSupport(bool analyzerAvailable)
    {
        var handler = new StubHandler(apiAvailable: true, analyzerAvailable);
        using var httpClient = new HttpClient(handler);
        UpdateStateStore stateStore = CreateStateStore();
        await stateStore.SaveAsync(new InstallState { TosuVersion = "external-version", AddonVersion = "external-addon" });
        using var service = new UpdateService(httpClient, stateStore, tosuAssetPattern: null);

        UpdateResult result = await service.CheckComponentsAsync();

        Assert.False(service.SupportsManagedTosu);
        Assert.True(result.Success);
        Assert.Null(result.Warning);
        Assert.NotEqual("unsupported-platform", result.Compatibility);
        Assert.Equal("external-version", result.InstalledTosu);
        Assert.Equal("external-addon", result.InstalledAddon);
        Assert.Contains("/json/v2", handler.RequestPaths);
        Assert.Contains("/ManiaMapAnalyser/", handler.RequestPaths);
        Assert.Equal(3, handler.RequestPaths.Count);
        InstallState state = await stateStore.LoadAsync();
        Assert.Equal("external-version", state.TosuVersion);
        Assert.NotEqual(default, state.LastCheckUtc);
    }

    [Fact]
    public async Task MissingNativePackageAndServerReportsPlatformRequirementWithoutDownloadingComponents()
    {
        var handler = new StubHandler(apiAvailable: false, analyzerAvailable: false);
        using var httpClient = new HttpClient(handler);
        UpdateStateStore stateStore = CreateStateStore();
        using var service = new UpdateService(httpClient, stateStore, tosuAssetPattern: null);

        UpdateResult result = await service.CheckComponentsAsync();

        Assert.True(result.Success);
        Assert.Equal("unsupported-platform", result.Compatibility);
        Assert.Equal("update.warning_platform", result.Warning);
        Assert.False(result.UpdatedTosu);
        Assert.False(result.UpdatedAddon);
        Assert.Equal(2, handler.RequestPaths.Count);
        Assert.NotEqual(default, (await stateStore.LoadAsync()).LastCheckUtc);
    }

    [Fact]
    public async Task LauncherOnlyCheckReadsTheReleaseWithoutProbingOrInstallingComponents()
    {
        var handler = new StubHandler(apiAvailable: false, analyzerAvailable: false);
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, CreateStateStore(), null);
        var result = await service.CheckLauncherAsync();
        Assert.True(result.Success);
        Assert.True(result.LauncherUpdateAvailable);
        Assert.Equal("99.0.0", result.LatestLauncherVersion);
        Assert.Equal("/repos/rol1t/mania-map-analyzer-overlay/releases/latest", Assert.Single(handler.RequestPaths));
        Assert.False(Directory.Exists(_root));
    }

    private UpdateStateStore CreateStateStore() => new(
        Path.Combine(_root, "install-state.json"),
        Path.Combine(_root, "legacy", "install-state.json"),
        _root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class StubHandler(bool apiAvailable, bool analyzerAvailable) : HttpMessageHandler
    {
        public List<string> RequestPaths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            RequestPaths.Add(path);
            return path switch
            {
                "/repos/rol1t/mania-map-analyzer-overlay/releases/latest" => Task.FromResult(JsonResponse("{\"tag_name\":\"v99.0.0\",\"assets\":[]}")),
                "/json/v2" => Task.FromResult(apiAvailable
                    ? JsonResponse("{\"state\":{\"name\":\"SelectPlay\",\"number\":1}}")
                    : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
                "/ManiaMapAnalyser/" => Task.FromResult(new HttpResponseMessage(
                    analyzerAvailable ? HttpStatusCode.OK : HttpStatusCode.NotFound)),
                _ => throw new InvalidOperationException($"Unexpected download or request: {request.RequestUri}")
            };
        }

        private static HttpResponseMessage JsonResponse(string content) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }
}

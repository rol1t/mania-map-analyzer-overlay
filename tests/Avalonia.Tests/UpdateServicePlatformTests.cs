using System.Net;
using System.Text;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class UpdateServicePlatformTests
{
    [Fact]
    public async Task LauncherOnlyCheckReadsTheReleaseWithoutProbingOrInstallingComponents()
    {
        var handler = new StubHandler();
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http);
        var result = await service.CheckLauncherAsync();
        Assert.True(result.Success);
        Assert.True(result.LauncherUpdateAvailable);
        Assert.Equal("99.0.0", result.LatestLauncherVersion);
        Assert.Equal("/repos/rol1t/mania-map-analyzer-overlay/releases/latest", Assert.Single(handler.RequestPaths));
    }

    private sealed class StubHandler : HttpMessageHandler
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
                _ => throw new InvalidOperationException($"Unexpected download or request: {request.RequestUri}")
            };
        }

        private static HttpResponseMessage JsonResponse(string content) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }
}

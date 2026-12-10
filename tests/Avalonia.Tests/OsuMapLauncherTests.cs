using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class OsuMapLauncherTests
{
    [Fact]
    public void MapLaunchPassesTheBeatmapUriToTheSelectedClientExecutable()
    {
        var start = OsuMapLauncher.CreateStartInfo(@"C:\osu!\osu!.exe", 12345);

        Assert.Equal(@"C:\osu!\osu!.exe", start.FileName);
        Assert.Equal(@"C:\osu!", start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Equal(new[] { "osu://b/12345" }, start.ArgumentList);
    }
}

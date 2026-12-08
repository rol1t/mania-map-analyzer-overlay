using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LauncherRestartTests
{
    [Theory]
    [InlineData("Mania Map Analyzer Overlay.exe", false)]
    [InlineData("Mania Map Analyzer Overlay", false)]
    [InlineData("dotnet.exe", true)]
    [InlineData("dotnet", true)]
    public void RestartsTheSameLauncherAndReturnsToSourceSettings(string hostName, bool usesDotnet)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Mania Launcher");
        var executable = Path.Combine(directory, hostName);
        var assembly = Path.Combine(directory, "Mania Map Analyzer Overlay.dll");

        var start = LauncherRestart.CreateStartInfo(executable, assembly);

        Assert.Equal(executable, start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.True(start.RedirectStandardInput);
        string[] expected = usesDotnet
            ? [assembly, LauncherRestart.SourceChangedArgument]
            : [LauncherRestart.SourceChangedArgument];
        Assert.Equal(expected, start.ArgumentList.ToArray());
    }
}

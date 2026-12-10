using System.Runtime.CompilerServices;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

internal static class TestDataDirectory
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Environment.GetEnvironmentVariable("MANIA_TEST_PROFILE") is { Length: > 0 } directory)
        {
            AppPaths.UseDataDirectory(directory);
        }
    }
}

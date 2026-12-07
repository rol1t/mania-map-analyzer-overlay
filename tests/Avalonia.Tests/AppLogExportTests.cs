using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class AppLogExportTests
{
    [Fact]
    public void CopiesRecentErrorsWithoutExposingManiaTrackerKeys()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "Old entry\n" + new string('x', 2 * 1024 * 1024) +
                "\n[ERROR] Startup failed for mt_test-123\nStack trace\n");

            var exported = AppLogger.ReadExportSnapshot(path);

            Assert.DoesNotContain("Old entry", exported, StringComparison.Ordinal);
            Assert.DoesNotContain("mt_test-123", exported, StringComparison.Ordinal);
            Assert.Contains("[ERROR] Startup failed for [redacted]", exported, StringComparison.Ordinal);
            Assert.Contains("Stack trace", exported, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

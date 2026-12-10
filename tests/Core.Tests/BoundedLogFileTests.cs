using System.Text;
using ManiaMapAnalyzerOverlay.Core.Diagnostics;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Core.Tests;

public sealed class BoundedLogFileTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3 * 1024 * 1024)]
    public void RotationPreservesTheLastErrorAndDropsOlderData(int excessBytes)
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var stream = File.OpenWrite(path))
            {
                stream.Write("old data"u8);
                stream.Seek(BoundedLogFile.MaximumBytes - 32L + excessBytes, SeekOrigin.Begin);
                stream.Write("\n[ERROR] Ошибка фокуса\n"u8);
            }

            BoundedLogFile.Append(path, "[INFO] Application startup\n");

            var text = File.ReadAllText(path, new UTF8Encoding(false, true));
            Assert.Equal("[ERROR] Ошибка фокуса\n[INFO] Application startup\n", text);
            Assert.True(new FileInfo(path).Length <= BoundedLogFile.MaximumBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OversizedEntryAndConcurrentAppendsLeaveCompleteUtf8Lines()
    {
        var path = Path.GetTempFileName();
        try
        {
            BoundedLogFile.Append(path, new string('ж', 65535) + "🎵" + new string('я', BoundedLogFile.MaximumBytes));
            Parallel.For(0, 64, index => BoundedLogFile.Append(path, $"entry-{index:D2}\n"));

            var lines = File.ReadAllLines(path, new UTF8Encoding(false, true));
            Assert.EndsWith("[truncated]", lines[0], StringComparison.Ordinal);
            Assert.DoesNotContain('\uFFFD', lines[0]);
            Assert.Equal(Enumerable.Range(0, 64).Select(index => $"entry-{index:D2}"), lines.Skip(1).Order(StringComparer.Ordinal));
            Assert.True(new FileInfo(path).Length <= BoundedLogFile.MaximumBytes);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

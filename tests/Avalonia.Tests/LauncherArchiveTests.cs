using System.Security.Cryptography;
using Xunit;
using UpdaterProgram = ManiaMapAnalyzerOverlay.Updater.Program;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LauncherArchiveTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChecksTheDownloadedFileBeforeInstallingIt(bool validDigest)
    {
        var path = Path.GetTempFileName();
        try
        {
            byte[] archive = [1, 2, 3, 4];
            using var input = new MemoryStream(archive);
            var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(validDigest ? archive : [5]));
            var download = UpdaterProgram.SaveVerifiedArchiveAsync(input, path, digest);
            if (validDigest)
            {
                await download;
                Assert.Equal(archive, await File.ReadAllBytesAsync(path));
            }
            else
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => download);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}

using System.Security.Cryptography;
using Xunit;
using UpdaterProgram = ManiaMapAnalyzerOverlay.Updater.Program;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LauncherArchiveTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacesTheLauncherAndRollsBackIfItCannotStart(bool canStart)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(dir.FullName, "payload");
            var target = Path.Combine(dir.FullName, "launcher");
            File.WriteAllText(source, "updated");
            File.WriteAllText(target, "original");
            void Start()
            {
                Assert.Equal("updated", File.ReadAllText(target));
                if (!canStart)
                {
                    throw new IOException("Unable to launch");
                }
            }
            if (canStart)
            {
                UpdaterProgram.InstallLauncher(source, target, Start);
            }
            else
            {
                Assert.Throws<IOException>(() => UpdaterProgram.InstallLauncher(source, target, Start));
            }
            Assert.Equal(canStart ? "updated" : "original", File.ReadAllText(target));
            Assert.Equal(2, dir.GetFiles().Length);
        }
        finally
        {
            dir.Delete(true);
        }
    }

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

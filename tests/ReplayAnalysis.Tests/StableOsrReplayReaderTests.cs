using ManiaMapAnalyzerOverlay.ReplayAnalysis;

namespace ManiaMapAnalyzerOverlay.ReplayAnalysis.Tests;

public sealed class StableOsrReplayReaderTests
{
    [Fact]
    public void EmptyArtifactIsReportedAsCorrupt()
    {
        ReplayCorruptException exception = Assert.Throws<ReplayCorruptException>(
            () => StableOsrReplayReader.Read(ReadOnlyMemory<byte>.Empty));

        Assert.Equal("replay.corrupt", exception.Code);
    }

    [Fact]
    public void TruncatedHeaderIsReportedAsCorrupt()
    {
        ReplayCorruptException exception = Assert.Throws<ReplayCorruptException>(
            () => StableOsrReplayReader.Read(new byte[] { 3, 0, 0 }));

        Assert.Equal("replay.corrupt", exception.Code);
    }

    [Fact]
    public void InvalidOsuStringMarkerIsReportedAsCorrupt()
    {
        byte[] bytes = new byte[9];
        bytes[0] = 3;

        ReplayCorruptException exception = Assert.Throws<ReplayCorruptException>(
            () => StableOsrReplayReader.Read(bytes));

        Assert.Equal("replay.corrupt", exception.Code);
    }

    [Theory]
    [InlineData(20250107)]
    [InlineData(30000019)]
    public void ManiaReplayReadsTheColumnMaskFromTheXCoordinate(int version)
    {
        var frames = Convert.FromBase64String("XQAAgAApAAAAAAAAAAAYHx8EWDEQ8Pf9oJawXvFM8JgPImnhTmGc+f//kp4AAA==");
        using var data = new MemoryStream();
        using var header = new BinaryWriter(data);
        header.Write((byte)3);
        header.Write(version);
        header.Write(new byte[3]); // Beatmap hash, username, replay hash.
        foreach (var count in new ushort[] { 1, 2, 3, 4, 5, 6 })
        {
            header.Write(count);
        }

        header.Write(0); // Score.
        header.Write((ushort)1);
        header.Write(false);
        header.Write(0); // Mods.
        header.Write((byte)0); // Life graph.
        header.Write(0L); // Timestamp.
        header.Write(frames.Length);
        header.Write(frames);
        header.Write(0L); // Legacy score ID.

        var replay = version >= 30000000 ? LazerReplayDecoder.Read(data.ToArray()) : StableOsrReplayReader.Read(data.ToArray());
        Assert.Equal((4, 1, 5, 2, 3, 6), (replay.Metadata.PerfectCount, replay.Metadata.GreatCount, replay.Metadata.GoodCount,
            replay.Metadata.OkCount, replay.Metadata.MehCount, replay.Metadata.MissCount));
        var decoded = replay.InputEvents;
        Assert.Collection(decoded,
            press => Assert.Equal((1000, 0, ReplayInputKind.Press), (press.MapTimeMs, press.Column, press.Kind)),
            release => Assert.Equal((1050, 0, ReplayInputKind.Release), (release.MapTimeMs, release.Column, release.Kind)));
    }
}

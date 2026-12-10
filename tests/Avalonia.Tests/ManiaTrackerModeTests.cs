using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Tosu;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Core.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ManiaTrackerModeTests
{
    [Fact]
    public void StartsLazerWithTheSelectedLocalSocketPort()
    {
        var executable = Path.Combine(Path.GetTempPath(), "osu lazer", "osu!.exe");
        var start = LazerLauncher.CreateStartInfo(executable, 49901);

        Assert.Equal(executable, start.FileName);
        Assert.Equal(Path.GetDirectoryName(executable), start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Equal("1", start.Environment["OSU_WEBSOCKET_SERVER"]);
        Assert.Equal("49901", start.Environment[LazerBeatmapFeed.PortVariable]);
        Assert.DoesNotContain("MANIA_TRACKER_KEY", start.Environment.Keys);
    }

    [Fact]
    public void FindsRenamedMacAppAndUsesItsDeclaredExecutable()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // The desktop app already loads Foundation through Avalonia's native host.
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var bundle = Path.Combine(directory.FullName, "Renamed lazer.app");
            var contents = Path.Combine(bundle, "Contents");
            var macOS = Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
            var executable = Path.Combine(macOS.FullName, "lazer-launcher");
            File.Copy("/usr/bin/true", executable);
            File.WriteAllText(Path.Combine(contents, "Info.plist"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0"><dict>
                    <key>CFBundleIdentifier</key><string>sh.ppy.osu.lazer</string>
                    <key>CFBundlePackageType</key><string>APPL</string>
                    <key>CFBundleExecutable</key><string>lazer-launcher</string>
                </dict></plist>
                """);

            Assert.Equal(executable, MacLazerApplication.FindInDirectory(directory.FullName));
            Assert.Equal(executable, LazerLauncher.FindExecutable(executable));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OldSourcePreferencesDoNotChangeTheLocalLibrary(bool tracker, bool local)
    {
        var saved = JsonSerializer.Serialize(new
        {
            UseManiaTracker = tracker,
            LazerLocalOnly = local,
            OfflineGame = "Stable"
        });
        var settings = JsonSerializer.Deserialize<LauncherSettings>(saved)!;
        Assert.Equal("Stable", settings.OfflineGame);
        Assert.DoesNotContain("UseManiaTracker", JsonSerializer.Serialize(settings));
        Assert.DoesNotContain("LazerLocalOnly", JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void LazerChangesMapAndActivityIndependently()
    {
        var state = new LazerFeedState(true, null, false);
        state = Apply(state, """
            {"type":"BeatmapStateWebSocketMessage","ruleset_id":3,
             "beatmap":{"beatmap_id":123,"beatmapset_id":456,"difficulty_name":"Expert","bpm":216,
                        "star_rating":5.2,"metadata":{"artist":"Artist","title":"Song","author":"Mapper"}},
             "mods":[{"acronym":"DT","settings":{"speed_change":1.2}}]}
            """);

        var map = Assert.IsType<LazerSelection>(state.Map);
        Assert.Equal(123, map.OnlineId);
        Assert.Equal("Mapper", map.Beatmap.Mapper);
        Assert.Equal("216", map.Beatmap.BpmLabel);
        Assert.Equal(1.2, map.Rate);
        Assert.True(map.SupportedMods);

        state = Apply(state, """{"type":"UserActivityWebSocketMessage","status":"InSoloGame"}""");
        Assert.True(state.IsPlaying);
        Assert.Same(map, state.Map);

        state = Apply(state, """
            {"type":"BeatmapStateWebSocketMessage","ruleset_id":3,
             "beatmap":{"beatmap_id":123,"beatmap_hash":"edited-hash","status":"LocallyModified"}}
            """);
        var editedMap = Assert.IsType<LazerSelection>(state.Map);
        Assert.Equal(0, editedMap.OnlineId);
        Assert.Equal("edited-hash", editedMap.Beatmap.Id);

        state = Apply(state, """{"type":"BeatmapStateWebSocketMessage","ruleset_id":0,"beatmap":{}}""");
        Assert.Null(state.Map);
    }

    [Theory]
    [InlineData("companella")]
    [InlineData("companella-radar")]
    [InlineData("mania-tracker-like")]
    public void TrackerDocumentUsesTheSelectedSkinWithoutTheTosuAdapter(string preset)
    {
        var settings = new LauncherSettings { AnalyzerProviderId = "missing", OverlayPresetId = preset };
        var presentation = new OverlayPresentationService();
        var scripts = presentation.Build(settings, overlayMode: false);

        Assert.Contains("id=\"tracker-host\"", presentation.ReadTrackerDocument(), StringComparison.Ordinal);
        Assert.Contains("overlay-summary-star", scripts.SetupScript, StringComparison.Ordinal);
        Assert.Contains("__overlayRenderViewState", scripts.ObserverScript, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v2", scripts.ObserverScript, StringComparison.Ordinal);
    }

    private static LazerFeedState Apply(LazerFeedState state, string json)
    {
        using var message = JsonDocument.Parse(json);
        return LazerBeatmapFeed.ApplyMessage(state, message.RootElement);
    }

}

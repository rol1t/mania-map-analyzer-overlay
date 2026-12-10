using System.Xml.Linq;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class LocalClientSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StableReaderPreservesTheExactDifficultyAndPlayingState(bool playing)
    {
        const string md5 = "78c482acd1d057095aa4e6841760efc2";
        Assert.Equal(new StableSelection(md5, playing), StableSelection.FromChecksum(md5, playing));
        Assert.Null(StableSelection.FromChecksum(null, playing));
        Assert.Null(StableSelection.FromChecksum("not-a-checksum", playing));
        Assert.Null(StableSelection.FromChecksum(new string('G', 32), playing));
    }

    [Fact]
    public void MatchingWindowTitlesOnlyIdentifyStableInTheSelectedInstallation()
    {
        var root = Path.Combine(Path.GetTempPath(), "osu!");
        var stable = Path.Combine(root, "osu!.exe");
        var lazer = Path.Combine(Path.GetTempPath(), "osulazer", "current", "osu!.exe");
        const string chart = "Camellia - Exit This Earth's Atomosphere [463.89 m/s]";
        const string title = "osu! - " + chart;

        Assert.Null(WindowsStableWindow.ChartTitle(root, lazer, title));
        Assert.Null(WindowsStableWindow.ChartTitle(root, null, title));
        Assert.Null(WindowsStableWindow.ChartTitle(root, stable, "osu!"));
        Assert.Equal(chart, WindowsStableWindow.ChartTitle(root, stable, title));
        Assert.Equal(chart, WindowsStableWindow.ChartTitle(root, stable, $"osu!  -  {chart} "));
        Assert.Null(WindowsStableWindow.ChartTitle(root, stable, "osu! - Artist - Song"));
    }

    [Fact]
    public void StableGameplayCanTakeOverFromAnIdleLazerAndYieldBackToItsLatestFrame()
    {
        var sent = new List<LocalGameFrame>();
        var clients = new LocalClientSelection(sent.Add, LocalLibrary.OsuMania);
        var menu = new LocalGameFrame(true, "practice.stable_menu", new()
        {
            GameClient = "stable"
        });
        var chart = menu with
        {
            StatusKey = "practice.stable_preview",
            View = menu.View with
            {
                Beatmap = new()
                {
                    Title = "Chart"
                }
            }
        };
        var idle = new LocalGameFrame(true, "tracker.local_ready", new()
        {
            GameClient = "lazer",
            Gameplay = new()
            {
                IsPlaying = false
            }
        });
        Assert.True(clients.CanProbe());
        Assert.True(clients.TryAttach());
        clients.PublishLazer(idle);
        clients.PublishExternal(menu);
        clients.PublishExternal(chart);
        Assert.Equal("Chart", sent[^1].View.Beatmap.Title);
        var updated = idle with
        {
            View = idle.View with
            {
                Beatmap = new()
                {
                    Title = "Next lazer chart"
                }
            }
        };
        clients.PublishLazer(updated);
        Assert.Equal("stable", sent[^1].View.GameClient);
        clients.PublishExternal(menu);
        Assert.Equal("Next lazer chart", sent[^1].View.Beatmap.Title);
        clients.PublishLazer(updated with
        {
            View = updated.View with
            {
                Gameplay = new()
                {
                    IsPlaying = true
                }
            }
        });
        clients.PublishExternal(chart);
        Assert.Equal("lazer", sent[^1].View.GameClient);
        clients.Detach();
        Assert.Equal("stable", sent[^1].View.GameClient);
    }

    [Fact]
    public void ActiveClientKeepsItsSessionAndDisconnectRestoresTheSelectedLibrary()
    {
        var sent = new List<LocalGameFrame>();
        var clients = new LocalClientSelection(sent.Add, LocalLibrary.Etterna);
        LocalGameFrame External(bool connected) => new(connected, "external", new()
        {
            GameClient = "etterna"
        });
        var lazer = new LocalGameFrame(true, "lazer", new()
        {
            GameClient = "lazer"
        });

        Assert.False(clients.CanProbe());
        clients.PublishExternal(External(false));
        Assert.True(clients.CanProbe());
        // The other client may finish connecting during the lazer handshake.
        clients.PublishExternal(External(true));
        Assert.False(clients.TryAttach());
        clients.PublishLazer(lazer);
        Assert.Equal(2, sent.Count);

        clients.PublishExternal(External(false));
        Assert.True(clients.TryAttach());
        Assert.False(clients.CanProbe());
        clients.PublishLazer(lazer);
        clients.PublishExternal(External(true));
        Assert.Equal("lazer", sent[^1].View.GameClient);

        clients.Detach();
        clients.PublishLazer(lazer);
        Assert.Equal("etterna", sent[^1].View.GameClient);
        Assert.True(sent[^1].Connected);
        Assert.False(clients.CanProbe());
        Assert.Equal(Enumerable.Range(1, sent.Count).Select(i => (long)i), sent.Select(f => f.View.Version));
    }

    [Fact]
    public void NormalLaunchSetupUsesAnArgumentListOnMacAndQuotesTheLinuxPath()
    {
        var agent = XDocument.Parse(LazerLaunchSetup.MacAgent);
        Assert.Equal(new[] { "/bin/launchctl", "setenv", "OSU_WEBSOCKET_SERVER", "1" },
            agent.Descendants("array").Single().Elements("string").Select(e => e.Value));
        Assert.NotNull(agent.Descendants("true").SingleOrDefault());

        var desktop = LazerLaunchSetup.LinuxEntry("/home/me/100% weird $osu/\"lazer\".AppImage");
        Assert.Contains("""Exec=/usr/bin/env OSU_WEBSOCKET_SERVER=1 "/home/me/100%% weird \\$osu/\\"lazer\\".AppImage" """.TrimEnd(), desktop);
        Assert.Throws<ArgumentException>(() => LazerLaunchSetup.LinuxEntry("/home/osu\nOther=value"));
    }
}

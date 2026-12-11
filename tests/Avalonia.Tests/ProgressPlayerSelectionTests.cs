using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class ProgressPlayerSelectionTests
{
    [Fact]
    public void RequestedPlayerSurvivesAnEmptyArchiveAndIsRestoredWhenItArrives()
    {
        var selection = new ProgressPlayerSelection();

        Assert.Null(selection.Resolve([], "Rolit", null, allowSinglePlayerFallback: false));
        Assert.Equal("Rolit", selection.PreferredPlayer);
        Assert.Null(selection.Resolve(["Guest"], null, null, allowSinglePlayerFallback: false));
        Assert.Equal("rolit", selection.Resolve(["Guest", "rolit"], null, null, allowSinglePlayerFallback: false));
    }

    [Fact]
    public void ExplicitMissingPlayerDoesNotSilentlySelectAnotherSoleProfile()
    {
        var selection = new ProgressPlayerSelection();

        Assert.Null(selection.Resolve(["Guest"], "Rolit", null, allowSinglePlayerFallback: true));
    }

    [Fact]
    public void ManualSelectionReplacesThePersistedPreferenceAndUnconfiguredSinglePlayerCanFallback()
    {
        var selection = new ProgressPlayerSelection();
        selection.Remember("Guest");

        Assert.Equal("Guest", selection.Resolve(["Rolit", "Guest"], null, null, allowSinglePlayerFallback: false));
        selection.Remember("Rolit");
        Assert.Equal("Rolit", selection.Resolve(["Guest", "Rolit"], null, null, allowSinglePlayerFallback: false));

        var unconfigured = new ProgressPlayerSelection();
        Assert.Equal("Guest", unconfigured.Resolve(["Guest"], null, null, allowSinglePlayerFallback: true));
    }
}

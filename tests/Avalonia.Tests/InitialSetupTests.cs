using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.Views;
using Xunit;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

[Collection("Headless dashboard")]
public sealed class InitialSetupTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlansMapAndReplayOperationsIndependently(bool maps, bool plays)
    {
        var setup = new InitialSetup { PrepareMaps = maps, AnalyzePlays = plays, Player = "Selected" };
        Assert.Equal((maps, plays), SetupPreparation.Operations(setup, new("configured", null)));
        Assert.Equal((maps, false), SetupPreparation.Operations(setup with
        {
            Player = null
        }, new("configured", null)));
        Assert.Equal((false, false), SetupPreparation.Operations(setup, new(null, null)));
    }

    [Fact]
    public void ReopeningADraftDoesNotReplaceExistingSettingsOrMixKeyModesAndGoals()
    {
        var existing = JsonSerializer.Deserialize<LauncherSettings>("""{"Language":"ru","LauncherAccent":"sage","OfferReplayImport":true}""")!;
        Assert.Null(existing.Setup);
        Assert.True(SettingsStore.NewInstallation().Setup!.ShowOnLaunch);
        existing.SetupDraft = new InitialSetup { Step = SetupStep.Goal, FarmKeys = 7 }
            .WithProfile(SetupGoal.Farm, 7, new()
            {
                TargetPp = 250
            })
            .WithProfile(SetupGoal.Training, 7, new()
            {
                MaxMsd = 26
            })
            .WithProfile(SetupGoal.Farm, 4, new()
            {
                TargetPp = 100
            });
        var reloaded = JsonSerializer.Deserialize<LauncherSettings>(JsonSerializer.Serialize(existing))!;
        Assert.Equal("ru", reloaded.Language);
        Assert.Equal("sage", reloaded.LauncherAccent);
        Assert.Equal(SetupStep.Goal, reloaded.SetupDraft!.Step);
        Assert.Equal(250m, reloaded.SetupDraft.Profile(SetupGoal.Farm, 7).TargetPp);
        Assert.Equal(new PpRange(250, null), reloaded.SetupDraft.EffectiveFarmRange());
        Assert.Equal(26m, reloaded.SetupDraft.Profile(SetupGoal.Training, 7).MaxMsd);
        Assert.Equal(100m, reloaded.SetupDraft.Profile(SetupGoal.Farm, 4).TargetPp);
    }

    [Fact]
    public void OldTargetBecomesTheMinimumUntilTheUserSavesAFullRange()
    {
        var settings = JsonSerializer.Deserialize<LauncherSettings>("""{"Setup":{"Completed":true,"FarmTargetPp":320}}""")!;
        Assert.Equal(new PpRange(320, null), settings.CurrentFarmRange);
        settings.FarmRange = new(280, 360);
        var reloaded = JsonSerializer.Deserialize<LauncherSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(new PpRange(280, 360), reloaded.CurrentFarmRange);
    }

    [Fact]
    public async Task SkippingTheWizardProcessingAllowsManualSettingsWithoutStartingWork()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(() =>
        {
            InitialSetup? saved = null;
            var work = new SetupWork((_, _, _) => throw new InvalidOperationException("No preparation should start."));
            var window = new SetupWizard(new()
            {
                PrepareMaps = true,
                ShowOnLaunch = true
            }, work, (draft, complete) =>
            {
                saved = complete ? draft.Complete(previousAutomaticHistory: false) : draft;
                return true;
            });
            window.Show();
            try
            {
                Click("Secondary");
                Assert.Equal(SetupStep.Goal, saved!.Step);
                Assert.False(window.FindControl<StackPanel>("WorkPage")!.IsVisible);
                var goals = window.FindControl<TabStrip>("Goal")!;
                Assert.Equal((int)SetupGoal.Farm, goals.SelectedIndex);
                Assert.False(window.FindControl<StackPanel>("TrainingPanel")!.IsVisible);
                var target = window.FindControl<FarmTargetEditor>("FarmTargetEditor")!;
                Assert.Null(target.FindControl<NumericUpDown>("TargetAccuracy"));
                target.FindControl<NumericUpDown>("TargetPp")!.Value = 275;
                Assert.Equal(new FarmTarget(275, 97m), target.Target);
                goals.SelectedIndex = (int)SetupGoal.Training;
                Assert.True(window.FindControl<StackPanel>("TrainingPanel")!.IsVisible);
                goals.SelectedIndex = (int)SetupGoal.Farm;
                Assert.Equal(new FarmTarget(275, 97m), target.Target);
                Click("Next");
                Assert.Equal(SetupStep.Ready, saved!.Step);
                Click("Next");
                Assert.True(saved!.Completed);
                Assert.False(saved.AutomaticHistory);
                Assert.Equal(SetupPreparationChoice.Deferred, saved.Preparation);
                Assert.Equal(new FarmTarget(275, 97m), saved.FarmTarget);
                Assert.Null(work.Status);
            }
            finally
            {
                window.Close();
            }

            void Click(string name) => window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(SetupPreparationChoice.Deferred, false)]
    [InlineData(SetupPreparationChoice.Stopped, false)]
    [InlineData(SetupPreparationChoice.Started, true)]
    public void OnlyStartedWorkWithAnOwnerCanEnableAutomaticHistory(SetupPreparationChoice preparation, bool automatic)
    {
        var draft = new InitialSetup { AnalyzePlays = true, Player = "Selected", Preparation = preparation };
        Assert.Equal(automatic, draft.Complete(previousAutomaticHistory: false).AutomaticHistory);
        Assert.False((draft with
        {
            AnalyzePlays = false
        }).Complete(previousAutomaticHistory: true).AutomaticHistory);
        Assert.False((draft with
        {
            Player = null
        }).Complete(previousAutomaticHistory: false).AutomaticHistory);
    }

    [Fact]
    public async Task MovingOnAndClosingKeepsExplicitBackgroundWorkRunning()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(HomeDashboardTests));
        await session.Dispatch(async () =>
        {
            var draft = new InitialSetup { Preparation = SetupPreparationChoice.Started, Step = SetupStep.Preparation };
            var work = new SetupWork(async (_, progress, token) =>
            {
                progress.Report(new(Maps: new(3, 8, 1, []), Phase: "setup.maps_phase"));
                await Task.Delay(Timeout.Infinite, token);
            });
            var pending = work.StartAsync(draft);
            InitialSetup? saved = null;
            var window = new SetupWizard(draft, work, (state, _) =>
            {
                saved = state;
                return true;
            });
            window.Show();
            try
            {
                await Task.Yield();
                window.FindControl<Button>("Secondary")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(SetupStep.Goal, saved!.Step);
                Assert.Equal(2, saved.LastProgress!.Maps!.Prepared);
                Assert.True(work.Running);
                window.Close();
                Assert.True(work.Running);
            }
            finally
            {
                window.Close();
                work.Stop();
                await pending;
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void FarmFiltersUseTheVariantDifficultyRateAndOwnedPlayHistory()
    {
        var chart = new CatalogChart(new("hash", "Map", 4, 6, 12, 120000, true), new(null, null, 20));
        var profile = new SetupProfile { MinMsd = 21, MaxSeconds = 100, NoteType = SetupNoteType.Mixed, Familiarity = SetupFamiliarity.Familiar };
        var filters = new SetupPracticeFilters(profile, new HashSet<string> { "osu-12" }, false);
        Assert.False(filters.Includes(chart, 20, 1.5, .3, null));
        Assert.False(filters.Includes(chart, 25, 1, .3, null));
        Assert.False(filters.Includes(chart, 25, 1.5, .03, null));
        Assert.True(filters.Includes(chart, 25, 1.5, .3, null));
        Assert.False((filters with
        {
            Played = new HashSet<string>()
        }).Includes(chart, 25, 1.5, .3, null));
    }
}

using System.Globalization;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using Xunit;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Tests;

public sealed class PersonalAttemptTests
{
    private const string Player = "Rolit";
    private const string Hash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string Md5 = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
    private const string DifferentHash = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

    [Fact]
    public void Nb4PreservesTheExistingMinaCalcSkillMargin()
    {
        var profile = new RatingProfile(20.32, [21.39f, 21.74f, 19.93f, 22.31f, 14.87f, 19.64f, 22.39f], 3);
        double[] demands = [18.9, 24.4565, 13.78, 24.5641, 12.9, 15.3671, 18.66];
        var forecast = PracticeAdvisor.Estimate(profile, demands)!;
        Assert.Equal("Jumpstream", forecast.Skill);
        Assert.Equal(-2.7165, forecast.Margin, 4);
        Assert.Equal("dont-even-try", forecast.Tier);
        Assert.Equal("Stamina", EtternaPlayerRating.SkillNames[Array.IndexOf(demands, demands.Max())]);
        Assert.Equal(forecast, PracticeAdvisor.Estimate(profile with
        {
            Overall = 21.10
        }, demands));
    }

    [Fact]
    public void ExactlySeventyPercentOfPeakIsIncludedInTheWorkloadCalculation()
    {
        var profile = new RatingProfile(20, [13, 23, 20, 20, 20, 20, 20], 3);
        Assert.Equal("Stream", PracticeAdvisor.Estimate(profile, [14, 20, 0, 0, 0, 0, 0])!.Skill);
        Assert.Equal("Jumpstream", PracticeAdvisor.Estimate(profile, [13.9999, 20, 0, 0, 0, 0, 0])!.Skill);
    }

    [Fact]
    public void Nb4PassSuppliesProgressEvenWithoutASkillProfileOrReplaySsr()
    {
        var play = Attempt(1, .9461, 23.45) with
        {
            Judgements = new(3000, 1417, 300, 200, 14, 22)
        };
        var selected = Frame();
        var before = Index().Read(selected, Player);
        var after = Index(play).Read(selected, Player);

        Assert.Equal(AttemptGoal.Pass, before.Goal);
        Assert.Equal(AttemptAchievement.Passed, after.Achievement);
        Assert.Equal(AttemptGoal.Clear, after.Goal);
        Assert.Equal(1.39, after.PointsToClear!.Value, 8);
        Assert.Same(play, after.Latest);
        Assert.Same(play, after.BestAccuracy);
        Assert.Same(play, after.BestMsd);
        Assert.Null(play.Profile);
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("93.82%", ChartHistory.FormatDisplayAccuracy(play, culture));
        Assert.Contains("94.61%", ChartHistory.FormatStableAccuracyNote(play, culture));
    }

    [Fact]
    public void LaterFailureAndReimportPreserveBothIndependentRecords()
    {
        var accuracyRecord = Attempt(1, .966, 22);
        var msdRecord = Attempt(3, .95, 25);
        var failed = Attempt(4, .97, 30) with
        {
            Passed = false,
            Accuracy = .97
        };
        var unknown = Attempt(5, .999, 40) with
        {
            Passed = null
        };
        var first = Index(msdRecord, failed, accuracyRecord, accuracyRecord).Read(Frame(), Player);
        Assert.Same(failed, first.Latest);
        Assert.Same(msdRecord, first.Previous);
        Assert.Same(msdRecord, first.BestMsd);
        Assert.Same(accuracyRecord, first.BestAccuracy);
        Assert.Equal(3, first.AttemptCount);
        Assert.Equal(2, first.PassedCount);
        Assert.Equal(AttemptAchievement.Cleared, first.Achievement);
        Assert.Equal(AttemptGoal.None, first.Goal);
        Assert.Null(first.PointsToClear);
        Assert.Equal(AttemptAchievement.Failed, AttemptOutcomes.Achievement(failed));
        Assert.Equal(3.18, HomeAttemptDelta.Between(failed, first.Previous)!.AccuracyPoints!.Value, 8);

        var reopened = Index(unknown, accuracyRecord, msdRecord, failed).Read(Frame(), Player);
        Assert.Same(unknown, reopened.Latest);
        Assert.Equal(first.BestAccuracy, reopened.BestAccuracy);
        Assert.Equal(first.BestMsd, reopened.BestMsd);
        Assert.Equal(first.Achievement, reopened.Achievement);
        Assert.Equal("unknown", ChartHistory.Achievement(unknown));
    }

    [Theory]
    [InlineData(.94999, "passed", "94.99%")]
    [InlineData(.95, "almost", "95.00%")]
    [InlineData(.95999, "almost", "95.99%")]
    [InlineData(.96, "cleared", "96.00%")]
    public void AchievementUsesUnroundedStableThresholds(double accuracy, string expected, string displayed)
    {
        var play = Attempt(1, accuracy) with
        {
            Accuracy = .9999
        };
        Assert.Equal(expected, ChartHistory.Achievement(play));
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Contains(displayed, ChartHistory.FormatStableAccuracyNote(play, culture));
        Assert.Equal(displayed, (100 * ChartHistory.AccuracyForDisplay(accuracy, AttemptOutcomes.OsuClear)).ToString("0.00", culture) + "%");
    }

    [Fact]
    public void MissingStableEquivalentKeepsThePassWithoutANumericGoal()
    {
        var play = Attempt(1) with
        {
            Accuracy = .9999
        };
        Assert.Null(AttemptOutcomes.StableAccuracy(play));
        Assert.False(AttemptOutcomes.ClearedAtNormalRate(play));
        var summary = Index(play).Read(Frame(), Player);
        Assert.True(summary.HasPass);
        Assert.Equal(AttemptAchievement.Passed, summary.Achievement);
        Assert.Equal(AttemptGoal.Clear, summary.Goal);
        Assert.Null(summary.PointsToClear);
        Assert.Null(summary.BestMsd);
        Assert.Null(summary.BestAccuracy);
    }

    [Fact]
    public void StableV2NeedsTheClassicEquivalentButNativeStableUsesTheRecordedValue()
    {
        var stable = Attempt(1, source: "stable") with
        {
            Accuracy = .963
        };
        var v2 = stable with
        {
            Replay = stable.Replay! with
            {
                Mods = "V2"
            }
        };
        var restored = v2 with
        {
            Judgements = new(0, 95, 0, 0, 0, 5)
        };
        var restoredLazer = restored with
        {
            Replay = restored.Replay! with
            {
                Source = "lazer",
                Mods = ""
            }
        };
        Assert.Equal(.963, AttemptOutcomes.StableAccuracy(stable));
        Assert.True(AttemptOutcomes.ClearedAtNormalRate(stable));
        Assert.Null(AttemptOutcomes.StableAccuracy(v2));
        Assert.Equal(AttemptAchievement.Passed, AttemptOutcomes.Achievement(v2));
        Assert.Equal(.95, AttemptOutcomes.StableAccuracy(restored));
        Assert.Equal(.95, AttemptOutcomes.StableAccuracy(restoredLazer));
        Assert.Equal(AttemptAchievement.Almost, AttemptOutcomes.Achievement(restored));
        Assert.False(AttemptOutcomes.ClearedAtNormalRate(v2 with
        {
            StableAccuracy = 1
        }));
        Assert.Null(AttemptOutcomes.StableAccuracy(restored with
        {
            Judgements = new(-1, 100, 0, 0, 0, 1)
        }));
    }

    [Fact]
    public void SameIdIsNotASubstituteForRevisionPlayerClientOrKeys()
    {
        var verified = Attempt(1, .955);
        var different = Attempt(2, 1, hash: DifferentHash);
        var otherKeys = Attempt(3, 1, keys: 7);
        var otherClient = Attempt(4, 1, source: "stable");
        var otherPlayer = Attempt(5, 1) with
        {
            Replay = Attempt(5).Replay! with
            {
                Player = "Guest"
            }
        };
        var history = Index(verified, different, otherKeys, otherClient, otherPlayer);
        Assert.Same(verified, history.Read(Frame(), "ROLIT").BestAccuracy);
        Assert.Same(different, history.Read(Frame(hash: DifferentHash), Player).Latest);
        Assert.Same(otherClient, history.Read(Frame(client: "stable"), Player).Latest);
        Assert.Same(otherKeys, history.Read(Frame(keys: 7), Player).Latest);
        Assert.Null(history.LatestFor(Frame(), "Guest"));
        Assert.Null(history.LatestFor(Frame(hash: null), Player));
        Assert.Null(history.LatestFor(Frame() with
        {
            Connected = false
        }, Player));
    }

    [Fact]
    public void RatesModOrderNoModAndAdjustmentSettingsAreComparedExactly()
    {
        var normal = Attempt(1, .96, mods: "");
        var noFail = Attempt(2, .97, mods: "NF");
        var slow = Attempt(3, .97, rate: .75, mods: "HT");
        var fast = Attempt(4, .97, rate: 1.5, mods: "DT");
        var mirrored = Attempt(5, .97, rate: 1.1234, mods: "DT,MR");
        var da = Attempt(6, .98, mods: "DA") with
        {
            Replay = Attempt(6, mods: "DA").Replay! with
            {
                ModSettingsKey = "DA:OD6"
            }
        };
        var unknown = Attempt(7, 1, mods: "NM") with
        {
            Replay = Attempt(7, mods: "NM").Replay! with
            {
                ModsKnown = false
            }
        };
        var history = Index(normal, noFail, slow, fast, mirrored, da, unknown);

        Assert.Same(normal, history.LatestFor(Frame(), Player));
        Assert.Same(noFail, history.LatestFor(Frame(mods: "NF"), Player));
        Assert.Same(slow, history.LatestFor(Frame(rate: .75, mods: "DC"), Player));
        Assert.Same(fast, history.LatestFor(Frame(rate: 1.5, mods: "DT,NC"), Player));
        Assert.Same(mirrored, history.LatestFor(Frame(rate: 1.12341, mods: "MR+DT"), Player));
        Assert.Null(history.LatestFor(Frame(rate: 1.1235, mods: "MR+DT"), Player));
        Assert.Null(history.LatestFor(Frame(rate: 1.1234, mods: "DT"), Player));
        Assert.Null(history.LatestFor(Frame(mods: "DA"), Player));
        Assert.Same(da, history.LatestFor(Frame(mods: "DA") with
        {
            ModSettingsKey = "DA:OD6"
        }, Player));
        Assert.Null(history.LatestFor(Frame(mods: "DA") with
        {
            ModSettingsKey = "DA:OD8"
        }, Player));
        Assert.False(AttemptOutcomes.ClearedAtNormalRate(noFail));
        Assert.False(AttemptOutcomes.ClearedAtNormalRate(slow));
        Assert.False(AttemptOutcomes.ClearedAtNormalRate(fast));
    }

    [Fact]
    public void StableMenuCanOnlyShowSeparatelyLabeledKnownResults()
    {
        var play = Attempt(1, .96, source: "stable");
        var history = Index(play);
        var unknown = history.Read(Frame(client: "stable") with
        {
            ConditionsKnown = false
        }, Player);
        Assert.Same(play, unknown.OtherConditions);
        Assert.Null(unknown.Latest);
        Assert.Null(unknown.BestAccuracy);
        Assert.Equal(AttemptGoal.None, unknown.Goal);
        Assert.False(unknown.ConditionsKnown);
        Assert.Same(play, unknown.LatestOnChart);
    }

    [Fact]
    public void LatestVisibleAttemptCanBeFromAnotherVariantWithoutChangingExactVariantProgress()
    {
        var exact = Attempt(1, .96, msd: 22);
        var unknownMods = Attempt(2, .9483, msd: 23) with
        {
            Replay = Attempt(2).Replay! with
            {
                ModsKnown = false
            }
        };

        var summary = Index(exact, unknownMods).Read(Frame(), Player);

        Assert.Same(exact, summary.Latest);
        Assert.Same(unknownMods, summary.LatestOnChart);
        Assert.Same(exact, summary.BestAccuracy);
        Assert.Same(exact, summary.BestMsd);
        Assert.Null(summary.OtherConditions);
    }

    [Fact]
    public void VerifiedChecksumsBridgeOlderArchivesWithoutAllowingConflicts()
    {
        var legacy = Attempt(1, .96, hash: Md5);
        var modern = Attempt(2, .95);
        var frame = Frame() with
        {
            BeatmapChecksum = Md5.ToLowerInvariant()
        };
        var oldArchive = Index(legacy, modern).Read(frame, Player);
        Assert.Same(modern, oldArchive.Latest);
        Assert.Same(legacy, oldArchive.BestAccuracy);
        Assert.Equal(2, oldArchive.AttemptCount);

        modern = modern with
        {
            Replay = modern.Replay! with
            {
                BeatmapMd5 = Md5
            }
        };
        var verifiedArchive = Index(legacy, modern);
        Assert.Same(modern, verifiedArchive.LatestFor(Frame(), Player));
        Assert.Same(legacy, verifiedArchive.Read(Frame(), Player).BestAccuracy);
        Assert.Same(legacy, verifiedArchive.PreviousFor(Frame(), Player, modern));
        Assert.Null(verifiedArchive.LatestFor(frame with
        {
            FileHash = DifferentHash
        }, Player));

        var conflicting = Attempt(3, 1, hash: DifferentHash) with
        {
            Replay = Attempt(3, hash: DifferentHash).Replay! with
            {
                BeatmapMd5 = Md5
            }
        };
        var ambiguous = Index(legacy, modern, conflicting);
        Assert.Same(modern, ambiguous.Read(frame, Player).BestAccuracy);
        Assert.Null(ambiguous.LatestFor(Frame(hash: null) with
        {
            BeatmapChecksum = Md5
        }, Player));
    }

    [Fact]
    public void SharedIndexIsCachedOnlyForTheSameArchiveSnapshotAndPlayer()
    {
        Play[] first = [Attempt(1, .94)];
        var cached = HomeAttemptHistory.For(first, "ROLIT", LocalLibrary.OsuMania);
        Assert.Same(cached, HomeAttemptHistory.For(first, Player, LocalLibrary.OsuMania));
        Assert.NotSame(cached, HomeAttemptHistory.For(first, "Guest", LocalLibrary.OsuMania));
        Assert.NotSame(cached, HomeAttemptHistory.For(first, Player, LocalLibrary.Etterna));
        Play[] updated = [first[0], Attempt(2, .965)];
        var afterPlay = HomeAttemptHistory.For(updated, Player, LocalLibrary.OsuMania);
        Assert.Equal(AttemptAchievement.Cleared, afterPlay.Read(Frame(), Player).Achievement);
        Assert.Equal(AttemptAchievement.Passed, cached.Read(Frame(), Player).Achievement);
    }

    private static Play Attempt(int id, double? stableAccuracy = null, double? msd = null, int keys = 4,
        string source = "lazer", string hash = Hash, double rate = 1, string mods = "NM") =>
        new(msd, .9382, rate, "MinaCalc", DateTimeOffset.UnixEpoch.AddMinutes(id),
            Passed: true, StableAccuracy: stableAccuracy, Chart: source == "stable" ? "stable-1938170" : "osu-1938170", Keys: keys,
            Replay: new(new Guid(id, 0, 0, new byte[8]), hash, "", "v", Player, mods, true,
                "DJ Sharpnel – Cyber Inductance (Speed Up Ver.) [NB4]", 0, source));

    private static LocalGameFrame Frame(string? hash = Hash, string client = "lazer", int keys = 4, double rate = 1, string? mods = "NM") =>
        new(true, "tracker.local_ready", new OverlayViewState
        {
            GameClient = client,
            Beatmap = new() { Id = "1938170", Title = "Cyber Inductance (Speed Up Ver.)" },
            Difficulty = new() { Keys = keys, ChartRate = rate, ChartMods = mods }
        }, FileHash: hash);

    private static HomeAttemptHistory Index(params Play[] archive) => new(archive, Player, LocalLibrary.OsuMania);
}

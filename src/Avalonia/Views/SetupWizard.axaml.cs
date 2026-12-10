using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class SetupWizard : Window
{
    private InitialSetup _draft = new();
    private readonly SetupWork? _work;
    private readonly Func<InitialSetup, bool, bool>? _save;
    private CancellationTokenSource? _discovery;
    private OsuDataLocations _locations = new(null, null);
    private string[] _owners = [];
    private bool _rendering, _completed, _discovering;
    private static readonly int[] _keyModes = [4, 6, 7];

    public SetupWizard()
    {
        InitializeComponent();
    }

    internal SetupWizard(InitialSetup draft, SetupWork work, Func<InitialSetup, bool, bool> save) : this()
    {
        _work = work;
        _save = save;
        _draft = draft;
        Localize();
        Goal.SelectionChanged += Goal_Changed;
        _work.Changed += WorkChanged;
        Opened += (_, _) =>
        {
            if (_draft.Step == SetupStep.Data)
            {
                _ = DiscoverAsync();
            }
            FocusStep();
        };
        Closing += (_, args) =>
        {
            if (!_completed)
            {
                CaptureProfile();
                if (!Save(false) && args.CloseReason != WindowCloseReason.ApplicationShutdown &&
                    args.CloseReason != WindowCloseReason.OwnerWindowClosing)
                {
                    args.Cancel = true;
                    return;
                }
                if (_draft.Step == SetupStep.Preparation)
                {
                    _work.Stop();
                }
            }
        };
        Closed += (_, _) =>
        {
            _work.Changed -= WorkChanged;
            _discovery?.Cancel();
        };
        Draw();
    }

    private void Localize()
    {
        Title = T("title");
        LocationsLabel.Text = T("locations");
        Maps.Content = T("maps");
        MapsHint.Text = T("maps_hint");
        Plays.Content = T("plays");
        PlaysHint.Text = T("plays_hint");
        LinkedMapsHint.Text = T("linked_maps");
        Privacy.Text = T("privacy");
        PickFolder.Content = T("pick_folder");
        ResetFolders.Content = T("reset_folders");
        OwnerLabel.Text = T("owner");
        Stop.Content = T("stop");
        Back.Content = T("back");
        AutomationProperties.SetName(Goal, T("goal"));
        KeysLabel.Text = T("keys");
        MsdLabel.Text = T("msd");
        DurationLabel.Text = T("duration");
        SetBoundsLabels(MinMsd, MaxMsd, MsdLabel.Text);
        SetBoundsLabels(MinTime, MaxTime, DurationLabel.Text);
        NotesLabel.Text = T("notes");
        FarmTargetEditor.Localize();
        FarmHint.Text = T("farm_auto_hint");
        DirectionLabel.Text = T("direction");
        Dan.PlaceholderText = T("dan_placeholder");
        Goal.ItemsSource = new[] { T("farm"), T("training"), T("map_analysis") };
        Notes.ItemsSource = new[] { T("any"), "Rice", T("mixed"), "LN" };
        Direction.ItemsSource = new[] { T("challenge"), T("skill"), T("dan") };
        Skill.ItemsSource = EtternaPlayerRating.SkillNames;
        Keys.ItemsSource = _keyModes.Select(keys => $"{keys}K").ToArray();
    }

    private static void SetBoundsLabels(NumericUpDown min, NumericUpDown max, string label)
    {
        min.PlaceholderText = T("min");
        max.PlaceholderText = T("max");
        AutomationProperties.SetName(min, label + " · " + T("min"));
        AutomationProperties.SetName(max, label + " · " + T("max"));
    }

    private void Draw()
    {
        if (_work is null)
        {
            return;
        }
        _rendering = true;
        try
        {
            var step = _draft.Step;
            var section = step.ToString().ToLowerInvariant();
            StepLabel.Text = UiText.Format("setup.step", (int)step + 1, T(section + "_tab"));
            Heading.Text = T(section + "_title");
            Description.Text = T(section + "_hint");
            DataPage.IsVisible = step == SetupStep.Data;
            WorkPage.IsVisible = step == SetupStep.Preparation;
            GoalPage.IsVisible = step == SetupStep.Goal;
            ReadyPage.IsVisible = step == SetupStep.Ready;
            Back.IsVisible = !DataPage.IsVisible;
            Back.IsEnabled = !WorkPage.IsVisible || !_work.Running;
            Secondary.IsVisible = DataPage.IsVisible || WorkPage.IsVisible && _work.Running;
            Secondary.Content = T(DataPage.IsVisible ? "skip" : "background");
            Next.IsVisible = !WorkPage.IsVisible || !_work.Running;
            Next.IsEnabled = true;
            Next.Content = T(ReadyPage.IsVisible ? "finish" : "continue");
            if (DataPage.IsVisible)
            {
                DrawData();
            }
            if (GoalPage.IsVisible)
            {
                LoadProfile();
            }
            DrawWork();
        }
        finally
        {
            _rendering = false;
        }
    }

    private void DrawData()
    {
        var running = _work?.Running == true;
        Maps.IsChecked = _draft.PrepareMaps;
        Plays.IsChecked = _draft.AnalyzePlays;
        Maps.IsEnabled = Plays.IsEnabled = !running;
        LinkedMapsHint.IsVisible = !_draft.PrepareMaps && _draft.AnalyzePlays;
        OwnerPanel.IsVisible = _draft.AnalyzePlays;
        Owner.ItemsSource = _owners;
        Owner.SelectedItem = _owners.FirstOrDefault(name => string.Equals(name, _draft.Player, StringComparison.OrdinalIgnoreCase));
        Owner.IsEnabled = !running && !_discovering && _owners.Length > 0;
        if (OwnerStatus.Text != T("discovery_error"))
        {
            OwnerStatus.Text = _discovering ? UiText.Get("replay.scanning") : _owners.Length == 0 ? UiText.Get("replay.empty") : T("owner_hint");
        }
        Locations.Text = _locations.Available ? string.Join(Environment.NewLine, _locations.Paths) : T("no_locations");
        PickFolder.IsEnabled = StorageProvider.CanPickFolder && !running;
        ResetFolders.IsVisible = _draft.Folders.Length > 0;
        ResetFolders.IsEnabled = !running;
        Next.Content = T(running ? "show_work" : "start");
        Next.IsVisible = running || !_discovering && SetupPreparation.CanStart(_draft, _locations);
        Secondary.Content = T(_draft.PrepareMaps || _draft.AnalyzePlays ? "skip" : "continue");
        Secondary.IsVisible = !running;
    }

    private async Task DiscoverAsync()
    {
        _discovery?.Cancel();
        using var stop = new CancellationTokenSource();
        _discovery = stop;
        _discovering = true;
        OwnerStatus.Text = null;
        RefreshData();
        var snapshot = _draft;
        try
        {
            var locations = await Task.Run(() => OsuDataLocations.Resolve(snapshot.Folders), stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            _locations = locations;
            if (snapshot.AnalyzePlays && _locations.Available && !stop.IsCancellationRequested)
            {
                var names = await Task.Run(() =>
                {
                    using var import = new LocalReplayImport(LocalLibrary.OsuMania, stop.Token, locations);
                    return import.Players;
                }, stop.Token);
                if (!stop.IsCancellationRequested)
                {
                    _owners = names;
                    _draft = _draft with
                    {
                        Player = names.FirstOrDefault(p => string.Equals(p, _draft.Player, StringComparison.OrdinalIgnoreCase))
                    };
                }
            }
            else
            {
                _owners = [];
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception exception)
        {
            AppLogger.Warning("Finding local setup data", exception.Message, exception);
            if (_discovery == stop)
            {
                _owners = [];
                _draft = _draft with
                {
                    Player = null
                };
                OwnerStatus.Text = T("discovery_error");
            }
        }
        finally
        {
            if (_discovery == stop)
            {
                _discovery = null;
                _discovering = false;
                RefreshData();
            }
        }
    }

    private void RefreshData()
    {
        if (_draft.Step != SetupStep.Data)
        {
            return;
        }
        _rendering = true;
        try
        {
            DrawData();
        }
        finally
        {
            _rendering = false;
        }
    }

    private void Data_Changed(object? sender, RoutedEventArgs e)
    {
        if (_rendering || _work is null)
        {
            return;
        }
        var plays = Plays.IsChecked == true;
        var scan = plays != _draft.AnalyzePlays;
        _draft = _draft with
        {
            PrepareMaps = Maps.IsChecked == true,
            AnalyzePlays = plays
        };
        if (scan)
        {
            _ = DiscoverAsync();
        }
        else
        {
            RefreshData();
        }
    }

    private void Owner_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _work is not null)
        {
            _draft = _draft with
            {
                Player = Owner.SelectedItem as string
            };
            RefreshData();
        }
    }

    private async void PickFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new()
            {
                Title = T("pick_folder")
            });
            if (folders.Count == 0)
            {
                return;
            }
            if (folders[0].TryGetLocalPath() is not { } path ||
                !OsuDataLocations.IsStable(path) && !OsuDataLocations.IsLazer(path))
            {
                Error.Text = T("invalid_folder");
                return;
            }
            Error.Text = null;
            _draft = _draft with
            {
                Folders = _draft.Folders.Where(folder => !(OsuDataLocations.IsStable(path) && OsuDataLocations.IsStable(folder)) &&
                    !(OsuDataLocations.IsLazer(path) && OsuDataLocations.IsLazer(folder))).Append(path).ToArray()
            };
            await DiscoverAsync();
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Selecting a local data folder", exception.Message, exception);
            Error.Text = T("invalid_folder");
        }
    }

    private async void ResetFolders_Click(object? sender, RoutedEventArgs e)
    {
        _draft = _draft with
        {
            Folders = []
        };
        Error.Text = null;
        await DiscoverAsync();
    }

    private void WorkChanged()
    {
        if (_work is { Running: false, Status: not null } && _draft.Preparation == SetupPreparationChoice.Started)
        {
            if (_work.Status.Phase == "replay.cancelled")
            {
                _draft = _draft with
                {
                    Preparation = SetupPreparationChoice.Stopped
                };
            }
            Save(false);
        }
        DrawWork();
        if (WorkPage.IsVisible)
        {
            Back.IsEnabled = Next.IsVisible = _work?.Running == false;
            Secondary.IsVisible = _work?.Running == true;
            if (!_work!.Running)
            {
                Next.Focus();
            }
        }
        RefreshData();
    }

    private void DrawWork()
    {
        if (_work is null)
        {
            return;
        }
        var status = _draft.Preparation is SetupPreparationChoice.Started or SetupPreparationChoice.Stopped
            ? _work.Status?.Snapshot() ?? _draft.LastProgress : null;
        var phase = status?.Phase ?? "setup.searching";
        if (_draft.Preparation == SetupPreparationChoice.Stopped)
        {
            phase = "replay.cancelled";
        }
        else if (!_work.Running && phase is not ("setup.work_done" or "setup.work_error"))
        {
            phase = "setup.interrupted";
        }
        var counters = WorkSummary(status);
        WorkStatus.Text = string.Join(Environment.NewLine, new[] { UiText.Get(phase), counters }.Where(s => s.Length > 0));
        var (done, total) = status?.Phase == "setup.plays_phase"
            ? (status.Plays?.Done ?? 0, status.Plays?.Total ?? 0) : (status?.Maps?.Done ?? 0, status?.Maps?.Total ?? 0);
        WorkProgress.IsVisible = _work.Running;
        WorkProgress.IsIndeterminate = total == 0;
        WorkProgress.Maximum = Math.Max(1, total);
        WorkProgress.Value = done;
        Stop.IsVisible = _work.Running;
        if (ReadyPage.IsVisible)
        {
            var goal = (string?)Goal.Items[(int)_draft.Goal] ?? "";
            var profile = _draft.Profile(SetupGoal.Training, _draft.TrainingKeys);
            var detail = _draft.Goal switch
            {
                SetupGoal.Farm => " · " + UiText.Format("practice.pp_range_from", _draft.EffectiveFarmTarget().Pp),
                SetupGoal.Training => $" · {_draft.TrainingKeys}K · {Direction.Items[(int)profile.Direction]}" +
                    (profile.Direction == SetupTraining.Dan && !string.IsNullOrWhiteSpace(profile.TargetDan) ? $" · {profile.TargetDan}" : ""),
                _ => ""
            };
            var work = _draft.Preparation switch
            {
                SetupPreparationChoice.Deferred => T("deferred"),
                SetupPreparationChoice.None => T("no_work"),
                _ => WorkStatus.Text
            };
            Summary.Text = string.Join(Environment.NewLine, new[]
            {
                UiText.Format("setup.plan", T(_draft.PrepareMaps ? "enabled" : "disabled"), T(_draft.AnalyzePlays ? "enabled" : "disabled")),
                work, goal + detail, _draft.Goal == SetupGoal.Training ? TrainingSummary(profile) : null, T("edit_later")
            }.Where(line => !string.IsNullOrWhiteSpace(line)));
        }
    }

    private string TrainingSummary(SetupProfile profile)
    {
        var notes = (string?)Notes.Items[(int)profile.NoteType];
        var parts = new List<string?> { "NM · 1×", notes };
        var culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
        if (profile.MinMsd.HasValue || profile.MaxMsd.HasValue)
        {
            parts.Add($"MSD {profile.MinMsd?.ToString("0.##", culture) ?? "—"}–{profile.MaxMsd?.ToString("0.##", culture) ?? "—"}");
        }
        if (profile.MinSeconds.HasValue || profile.MaxSeconds.HasValue)
        {
            parts.Add(UiText.Format("setup.time_summary", profile.MinSeconds?.ToString(culture) ?? "—", profile.MaxSeconds?.ToString(culture) ?? "—"));
        }
        return string.Join(" · ", parts);
    }

    private static string WorkSummary(SetupProgressSnapshot? status)
    {
        var maps = status?.Maps is { Total: > 0 } m ? UiText.Format("setup.maps_count", m.Done, m.Total, m.Prepared, m.Skipped) : null;
        var plays = status?.Plays is { Total: > 0 } p ? UiText.Format("setup.plays_count", p.Done, p.Total, p.Prepared, p.Cached, p.Skipped) : null;
        return string.Join(Environment.NewLine, new[] { maps, plays,
            status?.MapIssue is { } mapIssue ? UiText.Get(mapIssue) : null,
            status?.PlayIssue is { } playIssue ? UiText.Get(playIssue) : null,
            status is not null && status.Missing + status.Unsupported + status.Unreadable > 0
                ? UiText.Format("setup.issues", status.Missing, status.Unsupported, status.Unreadable) : null,
            (status?.Maps?.Skipped > 0 || status?.Plays?.Skipped > 0) ? T("skipped_hint") : null
        }.OfType<string>());
    }

    private void LoadProfile()
    {
        Goal.SelectedIndex = (int)_draft.Goal;
        FarmPanel.IsVisible = _draft.Goal == SetupGoal.Farm;
        TrainingPanel.IsVisible = _draft.Goal == SetupGoal.Training;
        FarmTargetEditor.Display(_draft.EffectiveFarmTarget());
        if (!TrainingPanel.IsVisible)
        {
            return;
        }
        var profile = _draft.Profile(SetupGoal.Training, _draft.TrainingKeys);
        Keys.SelectedIndex = Array.IndexOf(_keyModes, _draft.TrainingKeys);
        MinMsd.Value = profile.MinMsd;
        MaxMsd.Value = profile.MaxMsd;
        MinTime.Value = profile.MinSeconds;
        MaxTime.Value = profile.MaxSeconds;
        Notes.SelectedIndex = (int)profile.NoteType;
        Direction.SelectedIndex = (int)profile.Direction;
        Skill.SelectedItem = profile.Skill ?? EtternaPlayerRating.SkillNames.First();
        Dan.Text = profile.TargetDan;
        DrawTraining();
    }

    private bool CaptureProfile()
    {
        if (_draft.Step != SetupStep.Goal || _draft.Goal == SetupGoal.MapAnalysis)
        {
            return true;
        }
        if (_draft.Goal == SetupGoal.Farm)
        {
            _draft = _draft with
            {
                FarmTarget = FarmTargetEditor.Target
            };
            Error.Text = null;
            return true;
        }
        if (MinMsd.Value > MaxMsd.Value || MinTime.Value > MaxTime.Value)
        {
            Error.Text = T("invalid_range");
            return false;
        }
        _draft = _draft.WithProfile(SetupGoal.Training, _draft.TrainingKeys, new()
        {
            MinMsd = MinMsd.Value,
            MaxMsd = MaxMsd.Value,
            MinSeconds = (int?)MinTime.Value,
            MaxSeconds = (int?)MaxTime.Value,
            NoteType = (SetupNoteType)Math.Max(0, Notes.SelectedIndex),
            Rate = 1,
            Direction = (SetupTraining)Math.Max(0, Direction.SelectedIndex),
            Skill = _draft.TrainingKeys == 4 ? Skill.SelectedItem as string : null,
            TargetDan = Dan.Text?.Trim()
        });
        Error.Text = null;
        return true;
    }

    private void Goal_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _draft.Step == SetupStep.Goal && Goal.SelectedIndex >= 0)
        {
            if (CaptureProfile())
            {
                _draft = _draft with
                {
                    Goal = (SetupGoal)Goal.SelectedIndex
                };
            }
            Draw();
        }
    }

    private void Keys_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_rendering && _draft.Goal == SetupGoal.Training && Keys.SelectedIndex >= 0)
        {
            var keys = _keyModes[Keys.SelectedIndex];
            if (CaptureProfile())
            {
                _draft = _draft with
                {
                    TrainingKeys = keys
                };
            }
            Draw();
        }
    }

    private void Direction_Changed(object? sender, SelectionChangedEventArgs e) => DrawTraining();

    private void DrawTraining()
    {
        if (Skill is null || Dan is null || TrainingHint is null)
        {
            return;
        }
        Skill.IsVisible = Direction.SelectedIndex == (int)SetupTraining.Skill;
        Skill.IsEnabled = _draft.TrainingKeys == 4;
        Dan.IsVisible = Direction.SelectedIndex == (int)SetupTraining.Dan;
        TrainingHint.Text = T(Dan.IsVisible ? "dan_hint" : Skill.IsVisible && !Skill.IsEnabled ? "skill_4k" : "training_nm");
    }

    private void Stop_Click(object? sender, RoutedEventArgs e)
    {
        _draft = _draft with
        {
            Preparation = SetupPreparationChoice.Stopped
        };
        _work?.Stop();
        Save(false);
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (CaptureProfile())
        {
            var step = _draft.Step == SetupStep.Goal && _draft.Preparation is SetupPreparationChoice.None or SetupPreparationChoice.Deferred
                ? SetupStep.Data : _draft.Step - 1;
            MoveTo(step);
            if (step == SetupStep.Data)
            {
                _ = DiscoverAsync();
            }
        }
    }

    private void Secondary_Click(object? sender, RoutedEventArgs e)
    {
        if (_draft.Step == SetupStep.Preparation && _work?.Running == true)
        {
            MoveTo(SetupStep.Goal);
        }
        else if (_draft.Step == SetupStep.Data)
        {
            _draft = _draft with
            {
                Preparation = _draft.PrepareMaps || _draft.AnalyzePlays ? SetupPreparationChoice.Deferred : SetupPreparationChoice.None
            };
            MoveTo(SetupStep.Goal);
        }
    }

    private void Next_Click(object? sender, RoutedEventArgs e)
    {
        switch (_draft.Step)
        {
            case SetupStep.Data when _work?.Running == true:
                MoveTo(SetupStep.Preparation);
                break;
            case SetupStep.Data when SetupPreparation.CanStart(_draft, _locations):
                _work!.ClearResult();
                _draft = _draft with
                {
                    Preparation = SetupPreparationChoice.Started,
                    LastProgress = null
                };
                if (MoveTo(SetupStep.Preparation))
                {
                    _ = _work.StartAsync(_draft);
                }
                break;
            case SetupStep.Preparation:
                MoveTo(SetupStep.Goal);
                break;
            case SetupStep.Goal when CaptureProfile():
                MoveTo(SetupStep.Ready);
                break;
            case SetupStep.Ready when Save(true):
                _completed = true;
                Close();
                break;
        }
    }

    private bool MoveTo(SetupStep step)
    {
        var old = _draft.Step;
        _draft = _draft with
        {
            Step = step
        };
        if (!Save(false))
        {
            _draft = _draft with
            {
                Step = old
            };
            return false;
        }
        Scroll.Offset = default;
        Draw();
        FocusStep();
        return true;
    }

    private void FocusStep()
    {
        if (DataPage.IsVisible)
        {
            Maps.Focus();
        }
        else if (GoalPage.IsVisible)
        {
            Goal.Focus();
        }
        else if (!Next.Focus())
        {
            Secondary.Focus();
        }
    }

    private bool Save(bool complete)
    {
        if (_draft.Preparation is SetupPreparationChoice.Started or SetupPreparationChoice.Stopped &&
            _work?.Status is { } status)
        {
            _draft = _draft with
            {
                LastProgress = status.Snapshot()
            };
        }
        if (_save?.Invoke(_draft, complete) != true)
        {
            Error.Text = T("save_error");
            return false;
        }
        Error.Text = null;
        return true;
    }

    private static string T(string key) => UiText.Get("setup." + key);
}

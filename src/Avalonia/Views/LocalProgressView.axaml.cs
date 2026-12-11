using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Platform;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class LocalProgressView : UserControl
{
    private readonly CancellationTokenSource _closed = new();
    private CultureInfo _culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
    private IReadOnlyList<Play> _archive = [];
    private IReadOnlyList<Play> _sourceArchive = [];
    private PracticeCalibration? _calibration;
    private CancellationTokenSource? _calibrationStop;
    private (IReadOnlyList<Play> Archive, string Player, string Version)? _calibrationScope;
    private string _calculatorVersion = string.Empty;
    private LocalProgressReport? _report;
    private bool _populating;
    private long _loadedRevision = -1;
    private int _loadGeneration;
    private int _reportGeneration;
    private DateOnly? _activityWeekStart;
    private readonly HashSet<RatingSeries> _hiddenSeries = [];
    private LocalLibrary _client;
    private string? _activeGameClient;
    private bool _catalogOpened;
    private bool _farmCatalog;
    private int _catalogGeneration;
    private readonly List<CatalogChart> _catalog = [];
    private FarmCandidates? _farmCandidates;
    private (int Generation, int Count, RatingProfile? Profile, FarmAccuracyHistory? AccuracyHistory, FarmPlayerDans Dans, int Keys,
        bool Clearable, bool ExcludeSv, double? Rate, SetupPracticeFilters? Setup) _farmFilters;
    private readonly ObservableCollection<PracticeMapCardData> _suggestions = [];
    private int _catalogTotal, _catalogSkipped, _catalogDone;
    private CancellationTokenSource? _scan;
    private IDisposable? _pendingTargetRefresh;
    private FarmTarget _farmTarget = FarmTarget.Default;
    private int? _catalogFarmKeysOverride;
    private bool _updatingCatalogKeys;
    internal event Action? HomeContextChanged;
    internal event Action<FarmTarget>? FarmTargetChanged;
    private HomeAttemptHistory? _homeAttempts;
    private readonly ProgressPlayerSelection _playerSelection = new();
    private bool _practiceRequested;
    private InitialSetup? _initialSetup;
    private Dictionary<int, ISet<string>> _playedCharts = [];
    private InitialSetup? OsuSetup => _client == LocalLibrary.OsuMania ? _initialSetup : null;
    private bool AutomaticFarm => _client == LocalLibrary.OsuMania && (OsuSetup is not { Completed: true } setup ||
        setup.FarmTargetPp.HasValue || !setup.Farm.ContainsKey(setup.FarmKeys));
    private int? AutomaticFarmKeys => (Keys.SelectedItem as KeyMode)?.Keys ?? _catalogFarmKeysOverride;
    private bool CanPersonalize => OsuSetup is not { } setup || setup.AnalyzePlays &&
        !string.IsNullOrWhiteSpace(setup.Player) && string.Equals(setup.Player, SelectedPlayer, StringComparison.OrdinalIgnoreCase);
    internal HomePracticeContext HomeContext => new(_report, SelectedPlayer,
        CurrentKeys,
        OnlyClearable.IsChecked == true, WithoutSv.IsChecked == true, PpRange.Default,
        (FarmRate.SelectedItem as TabStripItem)?.Tag as double?, _homeAttempts,
        AutomaticFarm ? AutomaticFarmKeys : OsuSetup?.FarmKeys,
        OsuSetup is { Completed: true } training ? training.TrainingKeys : null,
        SetupFilters(true), SetupFilters(false), CanPersonalize, UseCatalogFarmKeys: AutomaticFarm, Target: _farmTarget, Calibration: _calibration);

    private int CurrentKeys => (Keys.SelectedItem as KeyMode)?.Keys ?? (CatalogKeys.SelectedItem as KeyMode)?.Keys ?? 4;

    private SetupPracticeFilters? SetupFilters(bool farm)
    {
        if (OsuSetup is not { Completed: true } setup || farm && AutomaticFarm || !farm && !setup.Training.ContainsKey(setup.TrainingKeys) &&
            setup.Goal != SetupGoal.Training)
        {
            return null;
        }
        var keys = farm ? setup.FarmKeys : setup.TrainingKeys;
        return new(setup.Profile(farm ? SetupGoal.Farm : SetupGoal.Training, keys),
            CanPersonalize ? _playedCharts.GetValueOrDefault(keys) : null, !farm, BrowseWithoutRating: !farm);
    }

    internal void ApplyInitialSetup(InitialSetup? setup, FarmTarget target)
    {
        if (_initialSetup != setup)
        {
            _catalogFarmKeysOverride = null;
        }
        _initialSetup = setup;
        _farmTarget = target;
        FarmTargets.Display(target);
        if (OsuSetup is { Completed: true } applied)
        {
            if (AutomaticFarm)
            {
                OnlyClearable.IsChecked = false;
                FarmRate.SelectedIndex = 0;
            }
            else if (applied.Goal == SetupGoal.Farm || applied.Farm.ContainsKey(applied.FarmKeys))
            {
                var farm = applied.Profile(SetupGoal.Farm, applied.FarmKeys);
                OnlyClearable.IsChecked = farm.OnlyClearable;
                FarmRate.SelectedIndex = farm.Rate switch
                {
                    1 => 1,
                    .75 => 2,
                    1.5 => 3,
                    _ => 0
                };
            }
            if (applied.Goal != SetupGoal.MapAnalysis)
            {
                Category.SelectedIndex = (int)(applied.Goal == SetupGoal.Farm ? PracticeCategory.Farm : PracticeCategory.Stretch);
            }
        }
        ReloadPracticeCatalog();
    }

    internal void ReloadPracticeCatalog()
    {
        ++_catalogGeneration;
        _catalogOpened = false;
        _catalog.Clear();
        _scan?.Cancel();
        RefreshPractice();
        if (IsEffectivelyVisible)
        {
            EnsurePracticeLoaded();
        }
    }

    internal void OpenPractice(PracticeCategory category)
    {
        _practiceRequested = true;
        Category.SelectedIndex = (int)category;
        Tabs.SelectedItem = PracticeTab;
        EnsurePracticeLoaded();
    }

    internal void EnsurePracticeLoaded()
    {
        if (Tabs.SelectedItem != PracticeTab)
        {
            return;
        }
        if (_catalogOpened && _farmCatalog != (Category.SelectedItem == FarmMode))
        {
            ++_catalogGeneration;
            _catalogOpened = false;
            _catalog.Clear();
            _scan?.Cancel();
        }
        if (!_catalogOpened)
        {
            _ = ReadCatalogAsync(false);
        }
    }
    internal Action<string>? PlayerChanged
    {
        get; set;
    }
    internal Func<bool, bool, IProgress<PracticeSearchResult>, CancellationToken, Task>? SearchPractice
    {
        get; set;
    }
    public LocalProgressView()
    {
        InitializeComponent();
        FarmTargets.TargetChanged += ChangeFarmTarget;
        Suggestions.ItemsSource = _suggestions;
        DailyPlot.SelectionChanged += UpdateDayDetails;
        Localize();
    }

    internal void Stop()
    {
        _closed.Cancel();
        HistoryBrowser.Stop();
        _pendingTargetRefresh?.Dispose();
        _scan?.Cancel();
    }

    internal void Localize()
    {
        _culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
        TitleLabel.Text = UiText.Get("progress.title");
        RatingTab.Header = UiText.Get("progress.trend");
        PracticeTab.Header = UiText.Get("progress.practice");
        PracticeButton.Content = UiText.Get(_scan is not null ? "replay.cancel" : _client == LocalLibrary.Etterna ? "practice.native_refresh" : "progress.find");
        StretchMode.Content = UiText.Get("practice.stretch");
        ClearMode.Content = UiText.Get("practice.clearable");
        FarmMode.Content = UiText.Get("practice.value");
        WarmupMode.Content = UiText.Get("practice.warmup");
        FirstPassMode.Content = UiText.Get("practice.first_pass");
        AutomationProperties.SetName(Category, UiText.Get("practice.mode"));
        ToolTip.SetTip(StretchMode, UiText.Get("practice.stretch_hint"));
        ToolTip.SetTip(ClearMode, UiText.Get(ClearHint));
        ToolTip.SetTip(FarmMode, UiText.Get("practice.value_hint"));
        ToolTip.SetTip(WarmupMode, UiText.Get("practice.warm_hint"));
        ToolTip.SetTip(FirstPassMode, UiText.Get("home.pass_hint"));
        ToolTip.SetTip(AllRatesOption, UiText.Get("chip.all"));
        FarmTargets.Localize();
        AutomationProperties.SetName(FarmRate, UiText.Get("practice.rate_filter"));
        AllRatesOption.Content = UiText.Get("practice.rate_all");
        SetModOption(NormalRateOption, _normal, "practice.rate_nm");
        SetModOption(HalfTimeOption, _halfTime, "practice.rate_half");
        SetModOption(DoubleTimeOption, _doubleTime, "practice.rate_double");
        OnlyClearable.Content = UiText.Get("practice.only");
        WithoutSv.Content = UiText.Get("practice.no_sv");
        RefreshPractice();
        Refresh.Content = UiText.Get("progress.refresh");
        Player.PlaceholderText = UiText.Get("replay.player");
        MsdLabel.Text = UiText.Get("progress.msd");
        CurrentSkillsHeading.Text = UiText.Get("progress.current_skills");
        NameDayButton(PreviousWeek, "progress.previous_week");
        NameDayButton(NextWeek, "progress.next_week");
        DrawActivityWeek();
        DrawSkills();
        DailyTab.Header = UiText.Get("progress.days");
        ChartsTab.Header = UiText.Get("progress.charts");
        DailyAttemptsOption.Content = UiText.Get("progress.attempts");
        NameDayButton(PreviousDay, "progress.previous_day");
        NameDayButton(NextDay, "progress.next_day");
        AutomationProperties.SetName(DailyPlot, UiText.Get("progress.days"));
        AutomationProperties.SetName(DailyMetricPicker, UiText.Get("progress.daily_metric"));
        UpdateDailyChart();
        HistoryBrowser.Localize();
    }

    internal void RefreshIfChanged()
    {
        if (Refresh.IsEnabled && _loadedRevision != PlayMsdHistory.ArchiveRevision)
        {
            _ = LoadAsync();
        }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await LoadAsync(reloadArchive: true);
    internal async Task LoadAsync(string? preferred = null, bool reloadArchive = false)
    {
        var revision = PlayMsdHistory.ArchiveRevision;
        var generation = ++_loadGeneration;
        Refresh.IsEnabled = false;
        var token = _closed.Token;
        try
        {
            var history = new PlayMsdHistory(AppPaths.PlayMsdDirectory);
            var (archive, calculatorVersion) = await Task.Run(async () =>
                (await history.ReadArchiveAsync(token, reloadArchive), LazerReplayImport.InstalledVersion.Value), token);
            token.ThrowIfCancellationRequested();
            if (generation != _loadGeneration)
            {
                return;
            }

            _loadedRevision = revision;
            _sourceArchive = archive;
            _archive = archive.Where(p => _client.Includes(p.Replay?.Source)).ToArray();
            _calculatorVersion = calculatorVersion;
            var players = _archive.Select(p => p.Replay!.Player).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase).ToArray();
            var selectedPlayer = _playerSelection.Resolve(players, preferred, Player.SelectedItem as string, OsuSetup is null);
            _populating = true;
            Player.ItemsSource = players;
            Player.SelectedItem = selectedPlayer;
            _populating = false;
            PopulateKeys();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Loading local progress", ex.Message);
            Summary.Text = UiText.Get("replay.error");
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                Refresh.IsEnabled = true;
            }
        }
    }

    private void Player_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_populating)
        {
            _activityWeekStart = null;
            if (Player.SelectedItem is string player)
            {
                _playerSelection.Remember(player);
                PlayerChanged?.Invoke(player);
            }

            PopulateKeys();
        }
    }

    private void PopulateKeys()
    {
        var prior = Keys.SelectedItem as KeyMode;
        var owner = SelectedPlayer;
        var plays = _archive.Where(p => string.Equals(p.Replay!.Player, owner, StringComparison.OrdinalIgnoreCase)).ToArray();
        var modes = plays.Select(p => p.Keys!.Value).Distinct().Order().Select(k => new KeyMode(k)).ToArray();
        var preferred = prior;
        if (preferred is null && AutomaticFarm && CanPersonalize)
        {
            preferred = plays.Where(play => play.Passed == true).GroupBy(play => play.Keys!.Value)
                .OrderByDescending(group => group.Select(LocalProgressReport.ChartKey).Distinct(StringComparer.OrdinalIgnoreCase).Count())
                .ThenBy(group => group.Key).Select(group => new KeyMode(group.Key)).FirstOrDefault();
        }
        _populating = true;
        Keys.ItemsSource = modes;
        Keys.SelectedItem = modes.FirstOrDefault(k => k == preferred) ?? modes.FirstOrDefault();
        _populating = false;
        Render();
    }

    private void Keys_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_populating)
        {
            _activityWeekStart = null;
            Render();
        }
    }

    private async void Render()
    {
        var generation = ++_reportGeneration;

        var archive = _archive;
        var sourceArchive = _sourceArchive;
        var version = _calculatorVersion;
        var library = _client;
        var owner = SelectedPlayer;
        var mode = Keys.SelectedItem as KeyMode;
        (LocalProgressReport? report, HomeAttemptHistory? attempts, Dictionary<int, ISet<string>> played) =
            owner is not null && mode is not null
            ? await Task.Run(() => (LocalProgressReport.Build(archive, owner, mode.Keys, TimeZoneInfo.Local, version),
                HomeAttemptHistory.For(sourceArchive, owner, library), PlayedCharts(archive, owner)))
            : (null, null, []);
        if (_closed.IsCancellationRequested || generation != _reportGeneration)
        {
            return;
        }

        var firstProfile = _report is null && report is not null;
        _report = report;
        _homeAttempts = attempts;
        UpdateCalibration(sourceArchive, CanPersonalize && library == LocalLibrary.OsuMania ? owner : null, version);
        _playedCharts = played;
        HistoryBrowser.SetReport(report, _client, Player.SelectedItem as string, (Keys.SelectedItem as KeyMode)?.Keys);
        TitleLabel.Text = owner is not null ? owner + "  ·  " + LocalGames.Name(_client) : UiText.Get("progress.title");
        Player.IsVisible = Player.ItemCount > 1 || Player.ItemCount == 1 && SelectedPlayer is null;
        Keys.IsVisible = Keys.ItemCount > 1;
        Metrics.IsVisible = RatingTab.IsVisible = DailyTab.IsVisible = ChartsTab.IsVisible = _report is not null;
        if (_report is null)
        {
            Tabs.SelectedItem = PracticeTab;
        }
        else if (firstProfile && !_practiceRequested)
        {
            Tabs.SelectedItem = RatingTab;
        }

        if (IsEffectivelyVisible && Tabs.SelectedItem == PracticeTab && !_catalogOpened && SearchPractice is not null)
        {
            _ = ReadCatalogAsync(false);
        }

        RefreshPractice();
        if (_report is null)
        {
            Summary.Text = UiText.Get(_archive.Count == 0 ? "progress.empty" : "progress.pick");
            return;
        }
        PersonalMsd.Text = Number(_report.PlayerRating);
        ToolTip.SetTip(PersonalMsd, UiText.Format("progress.rating_charts", _report.RatingCharts));
        ShowDan(Rc, _report.Rc?.Value);
        ShowDan(Ln, _report.Ln?.Value);
        Summary.Text = UiText.Format("progress.summary", _report.Attempts, _report.Charts.Count) + " " +
            (Keys.SelectedItem is KeyMode { Keys: 4 } ? UiText.Format("progress.rating_charts", _report.RatingCharts) :
                UiText.Get("progress.rating_4k"));
        if (_report.NeedsRatingImport)
        {
            Summary.Text += " " + UiText.Get("progress.rating_import");
        }
        UpdateDailyChart();
        DrawSkills();
        DrawActivityWeek();
    }

    private async void UpdateCalibration(IReadOnlyList<Play> archive, string? player, string version)
    {
        (IReadOnlyList<Play> Archive, string Player, string Version)? scope = player is null ? null : (archive, player, version);
        if (_calibrationScope == scope)
        {
            return;
        }
        _calibrationScope = scope;
        _calibration = null;
        _calibrationStop?.Cancel();
        if (player is null)
        {
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _calibrationStop = stop;
        try
        {
            var model = await PracticeCalibrationCache.For(archive, player, version, stop.Token);
            if (!stop.IsCancellationRequested && ReferenceEquals(_calibrationStop, stop) && CanPersonalize)
            {
                _calibration = model;
                RefreshPractice();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_calibrationStop, stop))
            {
                _calibrationStop = null;
            }
        }
    }

    private static void ShowDan(TextBlock level, string? fullName)
    {
        // Play DAN already includes its tier suffix, just as in the Graphite widget.
        var words = fullName?.Split(' ', 2);
        level.Text = words is [("Reform" or "Regular" or "LN"), var rank] ? rank : fullName ?? "—";
        ToolTip.SetTip(level, fullName);
    }

    private void RatingLayout_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var stacked = e.NewSize.Width < 660;
        Grid.SetColumnSpan(SkillPane, stacked ? 2 : 1);
        Grid.SetColumn(HistoryPane, stacked ? 0 : 1);
        Grid.SetColumnSpan(HistoryPane, stacked ? 2 : 1);
        Grid.SetRow(HistoryPane, stacked ? 1 : 0);
        HistoryPane.Margin = new global::Avalonia.Thickness(0, stacked ? 12 : 0, 0, 0);
    }

    private void SkillRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { DataContext: SkillBar row } toggle)
        {
            if (toggle.IsChecked == true)
            {
                _hiddenSeries.Remove(row.Series);
            }
            else
            {
                _hiddenSeries.Add(row.Series);
            }
            DrawTrend();
        }
    }

    private void DrawSkills()
    {
        var profile = _report?.Profile;
        SkillPane.IsVisible = profile is not null;
        if (profile is not null)
        {
            var maximum = Math.Max(1, RatingSeries.All.Max(s => s.Value(profile)));
            SkillValues.ItemsSource = RatingSeries.All.OrderBy(s => s.Skill.HasValue)
                .ThenByDescending(s => s.Value(profile))
                .Select(s => new SkillBar(s, s.Value(profile), maximum, Number(s.Value(profile)), !_hiddenSeries.Contains(s)))
                .ToArray();
        }
        else
        {
            SkillValues.ItemsSource = null;
        }
        DrawTrend();
    }

    private void DrawTrend()
    {
        var visible = RatingSeries.All.Where(s => !_hiddenSeries.Contains(s)).ToArray();
        Trend.IsVisible = _report?.Profile is not null && visible.Length > 0;
        ChartLegend.Text = UiText.Get(_report?.Profile is null ? "progress.no_rating" :
            visible.Length == 0 ? "progress.select_series" : "progress.legend");
        Trend.SetSeries(_report?.RatingHistory ?? [], visible, _culture);
    }

    private sealed record SkillBar(RatingSeries Series, double Value, double Maximum, string DisplayValue, bool Shown)
    {
        public string Label => Series.Label;
        public IBrush Color => Series.Color;
        public string AccessibleLabel => Label + " " + DisplayValue;
    }

    private void ChangeWeek_Click(object? sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var week = ActivityWeek.From(_report?.Days ?? [], today, _activityWeekStart);
        _activityWeekStart = week.Start.AddDays(sender == PreviousWeek ? -7 : 7);
        DrawActivityWeek();
    }

    private void DrawActivityWeek()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var week = ActivityWeek.From(_report?.Days ?? [], today, _activityWeekStart);
        _activityWeekStart = week.HasNext ? week.Start : null;
        PreviousWeek.IsEnabled = week.HasPrevious;
        NextWeek.IsEnabled = week.HasNext;
        var peak = Math.Max(1, week.Days.Max(d => d.Attempts));
        ActivityCaption.Text = UiText.Format("practice.activity", week.Start.ToString("d", _culture),
            week.Days[^1].Date.ToString("d", _culture), week.Days.Sum(d => d.Attempts));
        ActivityBars.ItemsSource = week.Days.Select(d => new ActivityBar(34.0 * d.Attempts / peak,
            d.Date > today ? "—" : d.Attempts.ToString(_culture), d.Date.ToString("ddd", _culture),
            UiText.Format("practice.day", d.Date.ToString("d", _culture), d.Attempts))).ToArray();
    }

    private static void NameDayButton(Button button, string key)
    {
        var label = UiText.Get(key);
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
    }

    private void DailyMetric_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (DailyPlot is not null)
        {
            UpdateDailyChart();
        }
    }

    private void UpdateDailyChart()
    {
        DailyAccuracyOption.Content = UiText.Get(_client == LocalLibrary.Etterna ? "progress.native_best" : "progress.best_accuracy");
        var metric = DailyMetricPicker.SelectedIndex switch
        {
            1 => DailyMetric.Attempts,
            2 => DailyMetric.Accuracy,
            _ => DailyMetric.Msd
        };
        DailyLegend.IsVisible = metric is DailyMetric.Msd or DailyMetric.Attempts;
        DailyPrimaryLabel.Text = UiText.Get(metric == DailyMetric.Attempts ? "progress.attempts" : "progress.median");
        DailySecondaryLabel.Text = UiText.Get(metric == DailyMetric.Attempts ? "progress.passed" : "progress.best");
        DailyPlot.SetSeries(_report?.Days ?? [], metric, _culture);
    }

    private void PreviousDay_Click(object? sender, RoutedEventArgs e) => DailyPlot.MoveSelection(-1);

    private void NextDay_Click(object? sender, RoutedEventArgs e) => DailyPlot.MoveSelection(1);

    private void UpdateDayDetails()
    {
        PreviousDay.IsEnabled = DailyPlot.HasPreviousDay;
        NextDay.IsEnabled = DailyPlot.HasNextDay;
        var day = DailyPlot.SelectedDay;
        DailyDate.Text = day?.Date.ToString("d", _culture);
        if (day is null)
        {
            DailyDetails.Text = string.Empty;
            return;
        }

        DailyDetails.Text = string.Join("   ·   ",
            $"{UiText.Get("progress.median")} {Number(day.MedianMsd)}", $"{UiText.Get("progress.best")} {Number(day.BestMsd)}",
            $"{UiText.Get("progress.attempts")} {day.Attempts}", $"{UiText.Get("progress.passed")} {day.Passed}",
            day.BestAccuracy is { } accuracy ? $"{DailyAccuracyOption.Content} {Number(100 * accuracy)}%" : $"{DailyAccuracyOption.Content} —");
    }

    private string ClearHint => _client == LocalLibrary.Etterna ? "practice.clear_hint_etterna" : "practice.clear_hint";
    internal string? SelectedPlayer => Player.SelectedItem as string;

    private static Dictionary<int, ISet<string>> PlayedCharts(IEnumerable<Play> archive, string player) =>
        archive.Where(p => p.Keys.HasValue && string.Equals(p.Replay?.Player, player, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => p.Keys!.Value).ToDictionary(group => group.Key,
                group => (ISet<string>)group.SelectMany(p => new[] { p.Replay!.ChartHash, LocalProgressReport.ChartKey(p) })
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));

    internal void ChangeClient(LocalLibrary game)
    {
        if (game == _client)
        {
            return;
        }

        _activityWeekStart = null;
        _client = game;
        _practiceRequested = false;
        ToolTip.SetTip(ClearMode, UiText.Get(ClearHint));
        _scan?.Cancel();
        PracticeButton.Content = UiText.Get(game == LocalLibrary.Etterna ? "practice.native_refresh" : "progress.find");
        ++_catalogGeneration;
        ++_loadGeneration;
        ++_reportGeneration;
        _catalogOpened = false;
        _catalog.Clear();
        _catalogDone = _catalogTotal = _catalogSkipped = 0;
        _report = null;
        _homeAttempts = null;
        HistoryBrowser.SetReport(null, game, null, null);
        _archive = [];
        _sourceArchive = [];
        UpdateCalibration(_sourceArchive, null, _calculatorVersion);
        if (game == LocalLibrary.Etterna && Category.SelectedItem == FarmMode)
        {
            Category.SelectedItem = StretchMode;
        }
        FarmMode.IsVisible = game == LocalLibrary.OsuMania;
        Metrics.IsVisible = RatingTab.IsVisible = DailyTab.IsVisible = ChartsTab.IsVisible = false;
        RefreshPractice();
    }

    private void Filter_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox catalogKeys && ReferenceEquals(catalogKeys, CatalogKeys) && AutomaticFarm)
        {
            if (_updatingCatalogKeys)
            {
                return;
            }
            _catalogFarmKeysOverride = (CatalogKeys.SelectedItem as KeyMode)?.Keys;
        }
        if (sender == Category && Category.SelectedIndex >= 0 && Tabs?.SelectedItem == PracticeTab &&
            _catalogOpened && _farmCatalog != (Category.SelectedIndex == (int)PracticeCategory.Farm))
        {
            ++_catalogGeneration;
            _catalogOpened = false;
            _catalog.Clear();
            if (_scan is { } running)
            {
                running.Cancel();
            }
            else
            {
                _ = ReadCatalogAsync(false);
            }
        }
        RefreshPractice();
    }
    private void Filter_Click(object? sender, RoutedEventArgs e) => RefreshPractice();
    private void InnerTab_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, e.Source) && IsEffectivelyVisible && Tabs is not null && SearchPractice is not null)
        {
            EnsurePracticeLoaded();
        }
    }
    private async void Practice_Click(object? sender, RoutedEventArgs e)
    {
        if (_scan is { } running)
        {
            running.Cancel();
            return;
        }
        await ReadCatalogAsync(true);
    }
    private async Task ReadCatalogAsync(bool prepare)
    {
        if (SearchPractice is not { } run || _closed.IsCancellationRequested || _scan is not null)
        {
            return;
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _scan = stop;
        _catalogOpened = true;
        _farmCatalog = Category.SelectedIndex == (int)PracticeCategory.Farm;
        var generation = ++_catalogGeneration;
        _catalog.Clear();
        _catalogDone = _catalogTotal = _catalogSkipped = 0;
        PracticeButton.Content = UiText.Get("replay.cancel");
        PracticeStatus.Text = UiText.Get("replay.scanning");
        var progress = new Progress<PracticeSearchResult>(result =>
        {
            if (generation != _catalogGeneration || stop.IsCancellationRequested)
            {
                return;
            }

            _catalog.AddRange(result.Batch);
            (_catalogDone, _catalogTotal, _catalogSkipped) = (result.Done, result.Total, result.Skipped);
            RefreshPractice();
        });
        try
        {
            await run(prepare, _farmCatalog, progress, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (generation == _catalogGeneration)
            {
                PracticeStatus.Text = UiText.Get("replay.cancelled");
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warning("Reading the local chart library", ex.Message);
            if (generation == _catalogGeneration)
            {
                PracticeStatus.Text = UiText.Get("progress.scan_error");
            }
        }
        finally
        {
            _scan = null;
            if (generation == _catalogGeneration && !stop.IsCancellationRequested && _catalogDone == _catalogTotal && _catalogTotal > 0)
            {
                RefreshPractice();
            }
            PracticeButton.Content = UiText.Get(_client == LocalLibrary.Etterna ? "practice.native_refresh" : "progress.find");
            if (generation != _catalogGeneration && Tabs.SelectedItem == PracticeTab && !_closed.IsCancellationRequested)
            {
                await ReadCatalogAsync(false);
            }
        }
    }

    private void RefreshPractice()
    {
        if (Category is null || PracticeStatus is null || WithoutSv is null || Suggestions is null)
        {
            return;
        }

        var category = (PracticeCategory)Math.Max(0, Category.SelectedIndex);
        var farm = category == PracticeCategory.Farm && _client != LocalLibrary.Etterna;
        OnlyClearable.IsVisible = FarmControls.IsVisible = FarmRate.IsVisible = farm;
        var setup = OsuSetup is { Completed: true } configured ? configured : null;
        var setupFilters = SetupFilters(farm);
        var automaticFarm = AutomaticFarm;
        var browse = _report is null && farm && (setup is null || automaticFarm);
        int[] modes = browse ? _catalog.Select(entry => entry.Chart.Keys).Distinct().Order().ToArray() : [];
        CatalogKeys.IsVisible = browse && modes.Length > 1;
        if (browse && !modes.SequenceEqual(CatalogKeys.Items.OfType<KeyMode>().Select(m => m.Keys)))
        {
            _updatingCatalogKeys = true;
            try
            {
                var previous = automaticFarm ? _catalogFarmKeysOverride : (CatalogKeys.SelectedItem as KeyMode)?.Keys;
                CatalogKeys.ItemsSource = modes.Select(k => new KeyMode(k)).ToArray();
                if (!automaticFarm)
                {
                    CatalogKeys.SelectedItem = CatalogKeys.Items.OfType<KeyMode>().FirstOrDefault(m => m.Keys == previous) ??
                        CatalogKeys.Items.OfType<KeyMode>().FirstOrDefault();
                }
            }
            finally
            {
                _updatingCatalogKeys = false;
            }
        }
        var keys = farm && automaticFarm ? AutomaticFarmKeys ?? PracticeAdvisor.DefaultFarmKeys(_catalog)
            : farm ? setup?.FarmKeys ?? CurrentKeys : setupFilters is null ? CurrentKeys : setup!.TrainingKeys;
        if (browse && automaticFarm && (CatalogKeys.SelectedItem as KeyMode)?.Keys != keys)
        {
            _updatingCatalogKeys = true;
            try
            {
                CatalogKeys.SelectedItem = CatalogKeys.Items.OfType<KeyMode>().FirstOrDefault(mode => mode.Keys == keys);
            }
            finally
            {
                _updatingCatalogKeys = false;
            }
        }
        var relevantReport = CanPersonalize && keys == CurrentKeys ? _report : null;
        var onlyClearable = farm && OnlyClearable.IsChecked == true;
        var excludeSv = WithoutSv.IsChecked == true;
        var playerDans = new FarmPlayerDans(relevantReport?.Rc, relevantReport?.Ln);
        FarmSelection? selection = null;
        if (farm)
        {
            var rate = (FarmRate.SelectedItem as TabStripItem)?.Tag as double?;
            var filters = (_catalogGeneration, _catalog.Count, relevantReport?.Profile, relevantReport?.FarmAccuracy,
                playerDans, keys, onlyClearable, excludeSv, rate, setupFilters);
            if (_farmCandidates is null || filters != _farmFilters)
            {
                _farmCandidates = PracticeAdvisor.PrepareFarm(_catalog, relevantReport?.Profile, keys, onlyClearable, excludeSv, rate,
                    playerDans: playerDans, filters: setupFilters, accuracyHistory: relevantReport?.FarmAccuracy);
                _farmFilters = filters;
            }
            selection = PracticeAdvisor.SelectFarmTarget(_farmCandidates, _farmTarget.Pp);
            FarmTargets.IsEnabled = selection.Available is not null;
            FarmTargets.Display(_farmTarget with
            {
                Pp = selection.MinimumTargetPp ?? _farmTarget.Pp
            }, selection.Available?.Maximum);
        }
        else
        {
            _farmCandidates = null;
        }
        BestFarmScore.IsVisible = selection?.Best is not null;
        if (selection?.Best is { Pp: { } bestPp, PpAccuracy: { } bestAccuracy } best)
        {
            BestFarmScore.Text = UiText.Format("practice.farm_best_score", PracticeAdvisor.DisplayPp(bestPp).ToString("N0", _culture),
                bestAccuracy.ToString("0.##", _culture));
            ToolTip.SetTip(BestFarmScore, best.Entry.Chart.Title);
        }
        var values = selection?.Maps ?? PracticeAdvisor.Recommend(_catalog, relevantReport?.Profile,
            CanPersonalize ? _homeAttempts : null, keys, category, onlyClearable, excludeSv, filters: setupFilters);
        var needsProfile = category != PracticeCategory.Farm || OnlyClearable.IsVisible && OnlyClearable.IsChecked == true;
        var hints = new[] { "practice.stretch_hint", ClearHint, "practice.value_hint", "practice.warm_hint", "home.pass_hint" };
        var hasRating = (relevantReport?.RatingCharts ?? 0) >= PracticeAdvisor.MinimumCharts;
        PracticeHint.Text = category == PracticeCategory.Stretch && setupFilters?.BrowseWithoutRating == true && !hasRating
            ? UiText.Get("setup.training_browse")
            : UiText.Get(hints[(int)category]) + (needsProfile && !hasRating ? " " + UiText.Get("progress.practice_min") : "");
        if (setupFilters is { } active)
        {
            PracticeHint.Text += " " + UiText.Format("setup.active_filters", keys);
            if (active.Profile.Familiarity != SetupFamiliarity.Any && active.Played is null)
            {
                PracticeHint.Text += " " + UiText.Get("setup.familiarity_unavailable");
            }
        }
        if (farm)
        {
            PracticeHint.Text += " " + (playerDans.HasRating
                ? UiText.Format("practice.farm_player_dans", playerDans.Rc?.Value ?? "—", playerDans.Ln?.Value ?? "—")
                : UiText.Get("practice.farm_no_player_dan"));
        }
        PracticeStatus.Text = UiText.Format("practice.cache_status", _catalog.Count, _catalogTotal, values.Length) +
            (_scan is not null && _catalogDone < _catalogTotal ? $"   {_catalogDone}/{_catalogTotal}" : "");
        if (selection is { Available: null } && _catalogOpened && _scan is null)
        {
            PracticeStatus.Text += "  " + UiText.Get("practice.no_farm_variants");
        }
        var cards = values.Select(map => PracticeMapCardData.From(
            PracticeAdvisor.DescribeSuggestion(map, relevantReport?.Profile, CanPersonalize ? _homeAttempts : null,
                CanPersonalize ? _calibration : null), _culture)).ToArray();
        // Keep image controls for unchanged results as successive batches arrive.
        for (var i = 0; i < cards.Length; i++)
        {
            var card = cards[i];
            var existing = _suggestions.FirstOrDefault(c => c.Hash == card.Hash && c.Rate == card.Rate);
            if (existing is null)
            {
                _suggestions.Insert(i, card);
                continue;
            }
            var position = _suggestions.IndexOf(existing);
            if (position != i)
            {
                _suggestions.Move(position, i);
            }
            if (existing != (card with
            {
                Chips = existing.Chips,
                Details = existing.Details
            }) || !existing.Chips.SequenceEqual(card.Chips) || !existing.Details.SequenceEqual(card.Details))
            {
                _suggestions[i] = card;
            }
        }
        while (_suggestions.Count > cards.Length)
        {
            _suggestions.RemoveAt(_suggestions.Count - 1);
        }
        HomeContextChanged?.Invoke();
    }

    private void ChangeFarmTarget(FarmTarget target)
    {
        if (_farmTarget != target)
        {
            _farmTarget = target;
            FarmTargetChanged?.Invoke(target);
        }
        _pendingTargetRefresh?.Dispose();
        _pendingTargetRefresh = DispatcherTimer.RunOnce(RefreshPractice, TimeSpan.FromMilliseconds(100));
    }

    private async void OpenMap_Click(object? sender, EventArgs e)
    {
        if (sender is PracticeMapCard { DataContext: PracticeMapCardData { OnlineId: > 0 } card })
        {
            await OpenMapAsync(card.OnlineId);
        }
    }

    internal async Task<bool> OpenMapAsync(int id)
    {
        if (id <= 0 || TopLevel.GetTopLevel(this) is not { } top)
        {
            return false;
        }
        var activeResult = OsuMapLauncher.TryLaunchInActiveClient(id, _activeGameClient);
        if (activeResult == MapLaunchResult.Launched)
        {
            return true;
        }
        if (activeResult == MapLaunchResult.Failed)
        {
            PracticeStatus.Text = UiText.Get("practice.open_failed");
            return false;
        }

        try
        {
            if (await top.Launcher.LaunchUriAsync(new Uri(OsuMapLauncher.CreateBeatmapUri(id))))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            AppLogger.Warning("Opening the beatmap in osu!", ex.Message, ex);
        }
        PracticeStatus.Text = UiText.Get("practice.open_failed");
        return false;
    }

    internal void SetActiveGameClient(string? client) => _activeGameClient = client;

    private static readonly MapChip _doubleTime = MapChip.Mod("DT");
    private static readonly MapChip _halfTime = MapChip.Mod("HT");
    private static readonly MapChip _normal = MapChip.Mod("NM");

    private static void SetModOption(TabStripItem item, MapChip chip, string label)
    {
        item.Content = chip.Label;
        item.Background = Brush.Parse(chip.Fill);
        var hint = UiText.Get(label);
        AutomationProperties.SetName(item, hint);
        ToolTip.SetTip(item, chip.Hint);
    }

    private sealed record ActivityBar(double Height, string Count, string Tick, string Label);

    private string Number(double? n) => n?.ToString("0.00", _culture) ?? "—";
    private sealed record KeyMode(int Keys)
    {
        public override string ToString() => $"{Keys}K";
    }
}

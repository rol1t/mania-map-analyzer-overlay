using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class HomeView : UserControl
{
    private HomeLayout _layout = new();
    private HomePreset _preset;
    private LocalLibrary _library;
    private HomePracticeContext? _context;
    private HomePools? _maps;
    private string _emptyKey = "home.loading";
    private LocalGameFrame? _frame;
    private HomeCatalog? _catalog;
    private Play? _attempt;
    private AttemptSummary? _selectedAttempts;
    private ReplayInspection? _inspection;
    private CancellationTokenSource? _inspectionStop;
    private bool _updatingWidgetSkin;
    private bool _showDifficultyChart = true;
    private bool _bannerUsesInlineRadar;
    private MapSkillRadarModel _radarModel = MapSkillRadarModel.Empty;
    private static CultureInfo Culture => CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
    internal event Action? CustomizeRequested;
    internal event Action<PracticeCategory>? CategoryRequested;
    internal event Action<PracticeCategory, bool>? ClearedFilterChanged;
    internal event Action<int>? MapRequested;
    internal event Action<bool>? WidgetSkinRequested;
    internal event Action<bool>? DifficultyChartVisibilityChanged;
    internal Border SkinPreviewHost => WidgetSkinHost;
    internal bool WidgetSkinEnabled => UpdateWidgetInHome.IsChecked == true;
    internal bool WidgetAreaVisible => WidgetPanel.IsVisible && WidgetSkinHost.IsVisible;
    private HomeShelfView[] Groups => [Warmup, Farm, Pass];

    public HomeView()
    {
        InitializeComponent();
        CoverBanner.SizeChanged += (_, e) =>
        {
            var wasInline = MapSkillRadarDisplay.FitsInline(e.PreviousSize);
            var isInline = MapSkillRadarDisplay.FitsInline(e.NewSize);
            if (wasInline != isInline && isInline)
            {
                CloseSkillsFlyout();
            }
            UpdateDifficultyChartVisibility();
        };
        foreach (var group in Groups)
        {
            group.OpenCategory += category => CategoryRequested?.Invoke(category);
            group.OpenMap += id => MapRequested?.Invoke(id);
            group.ClearedFilterChanged += (category, enabled) => ClearedFilterChanged?.Invoke(category, enabled);
        }
        LayoutRoot.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && Placement(e.PreviousSize.Width) != Placement(e.NewSize.Width))
            {
                ArrangeBlocks();
            }
        };
        ChartMetrics.SizeChanged += (_, e) =>
        {
            const double fullMetricRowWidth = 640;
            var oneRow = e.NewSize.Width >= fullMetricRowWidth;
            if (oneRow != (e.PreviousSize.Width >= fullMetricRowWidth))
            {
                Arrange(ChartMetrics, [DifficultyMetrics, DanMetrics], oneRow);
            }
        };
    }

    internal void Localize()
    {
        HomeTitle.Text = UiText.Get("home.title");
        ProfileMsdLabel.Text = UiText.Get("home.overall_msd");
        ToolTip.SetTip(ProfileMsdBlock, UiText.Get("home.player_msd"));
        ToolTip.SetTip(ProfileRcBlock, UiText.Get("home.player_rc"));
        ToolTip.SetTip(ProfileLnBlock, UiText.Get("home.player_ln"));
        Customize.Content = UiText.Get("home.customize");
        ShowSkills.Content = UiText.Get("home.map_skills");
        UpdateWidgetInHome.Content = UiText.Get("home.update_widget");
        ToolTip.SetTip(UpdateWidgetInHome, UiText.Get("home.update_widget_hint"));
        WidgetLabel.Text = UiText.Get("home.selected");
        ResultLabel.Text = UiText.Get("home.last");
        ResultMsdLabel.Text = UiText.Get("home.msd_score");
        ToolTip.SetTip(ResultMsdDelta, UiText.Get("home.msd_change_hint"));
        ToolTip.SetTip(ResultAccuracyDelta, UiText.Get("home.accuracy_change_hint"));
        Details.Content = UiText.Get("history.details");
        ChartChips.ItemsSource = null;
        DrawProfile();
        DrawFrame();
        DrawResult();
        DrawShelves();
    }

    internal void ApplyLayout(HomePreset preset, HomeLayout layout)
    {
        _preset = preset;
        _layout = layout;
        ArrangeBlocks();
        DrawProfile();
        DrawShelves();
        DrawResult();
        InspectVisibleAttempt();
    }

    internal void SetWidgetSkinEnabled(bool enabled)
    {
        _updatingWidgetSkin = true;
        try
        {
            UpdateWidgetInHome.IsChecked = enabled;
        }
        finally
        {
            _updatingWidgetSkin = false;
        }
        ApplyWidgetSkinVisibility(enabled);
    }

    private void ArrangeBlocks()
    {
        WidgetPanel.IsVisible = _layout.Widget;
        Result.IsVisible = _layout.Replay;
        Warmup.IsVisible = _layout.Warmup;
        Farm.IsVisible = _layout.Farm && _library == LocalLibrary.OsuMania;
        Pass.IsVisible = _layout.Pass;
        Pair.IsVisible = WidgetPanel.IsVisible || Result.IsVisible;
        Shelves.IsVisible = Groups.Any(s => s.IsVisible);
        var (board, splitPair, splitShelves) = Placement(LayoutRoot.Bounds.Width);
        foreach (var group in Groups)
        {
            group.SetStrip(board);
        }
        var pairWeight = board ? 1 / 1.8 : _preset == HomePreset.Compact ? 0.55 : 0.8;
        Arrange(Body, _layout.MapsFirst ? [Shelves, Pair] : [Pair, Shelves], board, _layout.MapsFirst ? 1 / pairWeight : pairWeight);
        var resultWeight = _preset switch
        {
            HomePreset.Results => 1.25,
            HomePreset.Balance => 0.8,
            _ => 1
        };
        Arrange(Pair, [Result, WidgetPanel], splitPair, resultWeight);
        Arrange(Shelves, Groups, splitShelves);
        CoverBanner.MinHeight = _preset == HomePreset.Compact ? 68 : 72;
        ResultAccuracy.FontSize = _preset == HomePreset.Results ? 30 : 23;
        Body.RowSpacing = _preset == HomePreset.Compact ? 5 : 9;
    }

    private (bool Board, bool SplitPair, bool SplitShelves) Placement(double width)
    {
        var shelfCount = Groups.Count(s => s.IsVisible);
        var board = _preset == HomePreset.Board && width >= 1260 && Pair.IsVisible && Shelves.IsVisible;
        // At narrower widths the chart and its axes, or the shelf headings and actions, need their own row.
        return (board, !board && width >= 900,
            !board && width >= shelfCount * 265 + Math.Max(0, shelfCount - 1) * Shelves.ColumnSpacing);
    }

    private static void Arrange(Grid grid, Control[] children, bool horizontal, double firstWeight = 1)
    {
        var columns = new ColumnDefinitions();
        var rows = new RowDefinitions();
        var index = 0;
        foreach (var child in children)
        {
            Grid.SetRow(child, child.IsVisible && !horizontal ? index : 0);
            Grid.SetColumn(child, child.IsVisible && horizontal ? index : 0);
            if (!child.IsVisible)
            {
                continue;
            }
            var length = new GridLength(index == 0 ? firstWeight : 1, GridUnitType.Star);
            if (horizontal)
            {
                columns.Add(new ColumnDefinition(length));
            }
            else
            {
                rows.Add(new RowDefinition(length));
            }
            index++;
        }
        if (columns.Count == 0)
        {
            columns.Add(new ColumnDefinition(GridLength.Star));
        }
        if (rows.Count == 0)
        {
            rows.Add(new RowDefinition(GridLength.Star));
        }
        grid.ColumnDefinitions = columns;
        grid.RowDefinitions = rows;
    }

    internal void ResetLibrary(LocalLibrary library)
    {
        _library = library;
        _catalog = null;
        _maps = null;
        _emptyKey = "home.loading";
        foreach (var group in Groups)
        {
            group.Reset();
        }
        SetFrame(null);
        SetContext(null);
        ArrangeBlocks();
        DrawShelves();
    }

    internal void SetContext(HomePracticeContext? context)
    {
        var scopeChanged = _context?.Player != context?.Player || _context?.Keys != context?.Keys;
        var previous = _selectedAttempts;
        var personalizationChanged = _context?.Personalize != context?.Personalize;
        _context = context;
        if (scopeChanged)
        {
            _maps = null;
            _emptyKey = "home.loading";
            foreach (var group in Groups)
            {
                group.Reset();
            }
            DrawShelves();
        }
        DrawProfile();
        RefreshSelectedAttempt();
        if (previous != _selectedAttempts || personalizationChanged || scopeChanged)
        {
            DrawFrame();
        }
    }

    private void RefreshSelectedAttempt(bool selectionStateChanged = false)
    {
        var previous = _selectedAttempts;
        _selectedAttempts = _context is { } context && !string.IsNullOrWhiteSpace(context.Player)
            ? context.Attempts?.Read(_frame, context.Player) : null;
        var attempt = _selectedAttempts?.LatestOnChart ?? _selectedAttempts?.Latest ?? _selectedAttempts?.OtherConditions;
        if (_attempt != attempt)
        {
            CancelInspection();
            _attempt = attempt;
            _inspection = null;
            Timing.Clear();
            DrawResult();
            InspectVisibleAttempt();
        }
        else if (previous != _selectedAttempts || selectionStateChanged && attempt is null)
        {
            DrawResult();
        }
    }

    private void DrawProfile()
    {
        Profile.IsVisible = _layout.Profile && !string.IsNullOrWhiteSpace(_context?.Player);
        if (_context is not { } context)
        {
            return;
        }
        ProfileIdentity.Text = context.Player;
        ProfileKeys.ItemsSource = context.Keys > 0 ? new[] { MapChip.Keys(context.Keys) } : null;
        ToolTip.SetTip(ProfileIdentity, ProfileIdentity.Text);
        Profile.Classes.Set("loading", context.Report is null && _maps is null && _emptyKey == "home.loading");
        ProfileMsd.Text = context.Report?.PlayerRating?.ToString("0.00", Culture) ?? "—";
        ToolTip.SetTip(ProfileMsdBlock, UiText.Format("progress.rating_charts", context.Report?.RatingCharts ?? 0));
        ProfileRc.Text = context.Report?.Rc?.Value ?? "—";
        ProfileLn.Text = context.Report?.Ln?.Value ?? "—";
    }

    internal void SetFrame(LocalGameFrame? frame)
    {
        var prior = _frame;
        var previous = _selectedAttempts;
        if (SelectedChartKey(prior) != SelectedChartKey(frame) || frame?.View.AnalysisPending == true)
        {
            CloseSkillsFlyout();
        }
        _frame = frame;
        RefreshSelectedAttempt(selectionStateChanged: (prior?.HasSelectedMap == true) != (frame?.HasSelectedMap == true));
        if (prior?.View.Gameplay.IsPlaying == true && frame?.View.Gameplay.IsPlaying != true)
        {
            InspectVisibleAttempt();
        }
        if (prior?.StatusKey != frame?.StatusKey || prior?.Connected != frame?.Connected || prior?.View.Beatmap != frame?.View.Beatmap ||
            prior?.View.Difficulty != frame?.View.Difficulty || prior?.View.Skills != frame?.View.Skills || prior?.View.Ranks != frame?.View.Ranks ||
            prior?.Artwork != frame?.Artwork || prior?.FileHash != frame?.FileHash || prior?.BeatmapChecksum != frame?.BeatmapChecksum ||
            prior?.View.AnalysisPending != frame?.View.AnalysisPending || prior?.ConditionsKnown != frame?.ConditionsKnown ||
            prior?.ModSettingsKey != frame?.ModSettingsKey || prior?.PersonalPlayer != frame?.PersonalPlayer ||
            previous != _selectedAttempts || frame is null)
        {
            DrawFrame();
        }
    }

    private void DrawFrame()
    {
        var view = _frame?.View;
        var map = view?.Beatmap;
        var difficulty = view?.Difficulty;
        var hasMap = _frame?.HasSelectedMap == true;
        SongName.Text = hasMap ? map!.Title : UiText.Get("home.no_map");
        SongMeta.Text = hasMap ? string.Join(" · ", new[] { map!.Artist, map.Version }.Where(s => !string.IsNullOrWhiteSpace(s))) : "";
        ToolTip.SetTip(SongName, SongName.Text);
        AutomationProperties.SetName(SongTitlePlate, string.Concat(WidgetLabel.Text, ": ", SongName.Text));
        SongArt.Artwork = hasMap ? _frame!.Artwork ?? _catalog?.FindArtwork(_frame) : null;
        CoverDifficulty.SetTimelines(hasMap ? difficulty?.RiceTimeline ?? difficulty?.Timeline : null,
            hasMap ? difficulty?.LnTimeline : null);
        RiceLegend.IsVisible = CoverDifficulty.HasRc;
        LongNoteLegend.IsVisible = CoverDifficulty.HasLn;
        DifficultyOverTimeLabel.Text = UiText.Get("home.difficulty_over_time");
        ChartMetrics.IsVisible = hasMap;
        var pending = hasMap && view!.AnalysisPending;
        ChartMetrics.Classes.Set("loading", pending);
        ChartBadgeRow.IsVisible = hasMap;
        PendingChips.IsVisible = pending;
        var overall = view?.Skills.FirstOrDefault(MapChip.IsOverall);
        Msd.Text = overall?.Value?.ToString("0.00", Culture) ?? "—";
        var radarSkills = hasMap && !pending ? view?.Skills : null;
        var radarOverall = radarSkills is null ? null : Msd.Text;
        if (!_radarModel.Matches(radarSkills, radarOverall, Culture))
        {
            _radarModel = MapSkillRadarModel.Create(radarSkills, radarOverall, Culture);
        }
        InlineSkillRadar.SetModel(_radarModel);
        FlyoutSkillRadar.SetModel(_radarModel);
        UpdateDifficultyChartVisibility();
        Stars.Text = difficulty?.StarRating?.ToString("0.00", Culture) ?? "—";
        Ln.Text = difficulty?.LnPercent is double ln ? ln.ToString("0.#", Culture) + "%" : "—";
        SetChartDan("rc-dan", RcDan);
        SetChartDan("ln-dan", LnDan);
        var chips = hasMap && !pending
            ? MapChip.SelectedMap(_frame!, SelectedPractice(), _context?.Personalize != false, TrustLivePersonalization).ToArray()
            : [];
        if (ChartChips.ItemsSource is not MapChip[] previous || !previous.SequenceEqual(chips))
        {
            ChartChips.ItemsSource = chips;
        }
        ChartChips.IsVisible = chips.Length > 0;
        WidgetStatus.Text = !hasMap ? UiText.Get(_frame?.StatusKey ??
            (_library == LocalLibrary.Etterna ? "practice.external_wait" : "tracker.waiting_lazer")) : null;
        WidgetStatus.IsVisible = !string.IsNullOrWhiteSpace(WidgetStatus.Text);

        void SetChartDan(string system, TextBlock value)
        {
            var rank = view?.Ranks.FirstOrDefault(r => r.SystemId == system);
            value.Text = string.IsNullOrWhiteSpace(rank?.Value) ? "—" : rank.Value;
            ToolTip.SetTip(value, value.Text + " · " + UiText.Get(rank is null ? "home.dan_missing" : rank.IsPrimary ? "home.dan_primary" : "home.dan_reference"));
        }
    }

    private ManiaMapAnalyzerOverlay.Core.Analysis.MapPracticeSnapshot? SelectedPractice()
    {
        var live = _frame?.View.Difficulty.PersonalPractice;
        if (_context is not { Personalize: true })
        {
            return live;
        }
        if (!TrustLivePersonalization && live is not null)
        {
            live = live with
            {
                WorkloadSource = null,
                HasSkillEstimate = false,
                ProfileCharts = 0,
                Forecast = null
            };
        }
        if (TrustLivePersonalization && _selectedAttempts is null)
        {
            return live;
        }
        return PracticePersonalization.WithAttempts(live ?? new(), _selectedAttempts);
    }

    private bool TrustLivePersonalization => _frame?.PersonalPlayer is not { } owner || _context is null ||
        string.Equals(owner, _context.Player, StringComparison.OrdinalIgnoreCase);

    internal void ShowMaps(HomeCatalog? catalog, HomePools? maps, string emptyKey)
    {
        _catalog = catalog;
        _maps = maps;
        _emptyKey = emptyKey;
        DrawProfile();
        DrawFrame();
        DrawShelves();
    }

    private void DrawShelves()
    {
        var empty = UiText.Get(_emptyKey);
        var profileHint = _maps is not null && (_context?.Report?.Profile?.Charts ?? 0) < PracticeAdvisor.MinimumCharts
            ? UiText.Get("progress.practice_min") : empty;
        var compact = _preset == HomePreset.Compact;
        var featured = _preset == HomePreset.Discover;
        var loading = _maps is null && _emptyKey == "home.loading";
        Warmup.SetMaps(PracticeCategory.Warmup, _maps?.Warmup ?? [], _layout.Count, UiText.Get("home.warm_hint"),
            profileHint, compact, featured, loading, _context?.ExcludeClearedWarmup == true);
        var farm = _maps?.Farm;
        var caption = (farm?.MinimumTargetPp ?? _context?.Target?.Pp) is { } minimum
            ? UiText.Format("practice.pp_range_from", minimum.ToString("N0", Culture))
            : _context?.FarmRange.Format(Culture) ?? "";
        var farmEmpty = farm?.Available is { } available ? UiText.Get("practice.pp_range_empty") + " " +
            UiText.Format("practice.pp_range_available", available.Format(Culture)) : empty;
        Farm.SetMaps(PracticeCategory.Farm, farm?.Maps ?? [], _layout.Count, caption, farmEmpty, compact, featured, loading);
        Pass.SetMaps(PracticeCategory.FirstPass, _maps?.Pass ?? [], _layout.Count, UiText.Get("home.pass_hint"),
            profileHint, compact, featured, loading, _context?.ExcludeClearedPass == true);
    }

    private void DrawResult()
    {
        var play = _attempt;
        var native = play?.Replay?.Source == "etterna";
        var exactVariantAttempt = play is not null && _selectedAttempts?.Latest == play;
        ResultLabel.Text = UiText.Get(play is null || exactVariantAttempt ? "home.last" : "home.other_variant");
        ResultTitle.Text = play?.Replay?.Title ?? UiText.Get(_frame?.HasSelectedMap == true ? "home.no_attempt" : "home.select_for_attempt");
        ToolTip.SetTip(ResultTitle, ResultTitle.Text);
        ResultChips.ItemsSource = play is null ? null : MapChip.ForReplay(play).ToArray();
        var stable = play is null ? null : AttemptOutcomes.StableAccuracy(play);
        ResultAccuracy.Text = play is null ? null : ChartHistory.FormatDisplayAccuracy(play, Culture);
        ResultMsd.Text = play?.Msd?.ToString("0.00", Culture) ?? "—";
        var previous = exactVariantAttempt ? _selectedAttempts?.Previous : null;
        var delta = play is null ? null : HomeAttemptDelta.Between(play, previous);
        ResultMsdDelta.Text = delta?.MsdPercent is double msdChange
            ? UiText.Format("home.msd_change", Signed(msdChange)) : "";
        ResultAccuracyDelta.Text = delta?.AccuracyPoints is double accuracyChange
            ? UiText.Format("home.accuracy_change", Signed(accuracyChange)) : "";
        ResultMsdDelta.IsVisible = !string.IsNullOrEmpty(ResultMsdDelta.Text);
        ResultAccuracyDelta.IsVisible = !string.IsNullOrEmpty(ResultAccuracyDelta.Text);
        OutcomeBadge.IsVisible = play is not null;
        if (play is not null)
        {
            var outcome = MapChip.Achievement(ChartHistory.Achievement(play), native ? "93% Wife" : "96% osu!stable");
            Outcome.Text = outcome.Label;
            OutcomeBadge.Background = Brush.Parse(outcome.Fill);
            ToolTip.SetTip(OutcomeBadge, outcome.Hint);
        }
        var misses = _inspection?.Counts?.ElementAtOrDefault(5) ?? play?.Judgements?.Miss;
        var stableAccuracyNote = play is null ? null : ChartHistory.FormatStableAccuracyNote(play, Culture, stable);
        var accuracyFact = native ? "Wife" : stableAccuracyNote ?? (stable.HasValue ? "osu!stable" : UiText.Get("history.accuracy_label"));
        var goal = exactVariantAttempt && _selectedAttempts is { } selectedAttempts
            ? PracticePresentation.Goal(PracticePersonalization.WithAttempts(SelectedPractice() ?? new(), selectedAttempts), Culture)
            : null;
        var record = exactVariantAttempt && _selectedAttempts?.BestAccuracy is { } best && best != play &&
            _selectedAttempts?.BestRelevantAccuracy is { } bestAccuracy
            ? UiText.Format("practice.best_accuracy", ChartHistory.FormatAchievementAccuracy(bestAccuracy, AttemptOutcomes.ClearAccuracy(best), Culture))
            : null;
        var bestMsd = exactVariantAttempt && _selectedAttempts?.BestMsd is { Msd: { } msd } bestMsdPlay && bestMsdPlay != play
            ? UiText.Get("practice.best_msd") + " " + msd.ToString("0.00", Culture)
            : null;
        ResultFacts.Text = string.Join("  ·  ", new[] { play is null ? null : accuracyFact, record, bestMsd, goal,
            misses.HasValue ? $"{UiText.Get("history.miss")} {misses}" : null,
            _inspection?.Timing?.Total.Ur is double ur ? $"{ur.ToString("0", Culture)} UR" : null,
            play?.CapturedAt.ToLocalTime().ToString("g", Culture) }.OfType<string>());
        Details.IsVisible = play is not null;
        var showTiming = play is not null && _preset is not (HomePreset.Compact or HomePreset.Discover);
        TimingSkeleton.IsVisible = showTiming && _inspection is null;
        Timing.IsVisible = showTiming && _inspection?.Timing is not null;
        Result.VerticalAlignment = TimingSkeleton.IsVisible || Timing.IsVisible ? VerticalAlignment.Stretch : VerticalAlignment.Top;

        static string Signed(double value) => (value > 0 ? "+" : "") + value.ToString("0.00", Culture);
    }

    internal void CancelInspection()
    {
        _inspectionStop?.Cancel();
        _inspectionStop = null;
    }

    internal async void InspectVisibleAttempt()
    {
        if (!IsEffectivelyVisible || !_layout.Replay || _frame?.View.Gameplay.IsPlaying == true ||
            _attempt is not { } play || _inspection is not null || _inspectionStop is not null)
        {
            return;
        }
        using var stop = new CancellationTokenSource();
        _inspectionStop = stop;
        try
        {
            var data = await Task.Run(() => ReplayInspection.LoadAsync(play, stop.Token), stop.Token);
            if (!stop.IsCancellationRequested)
            {
                _inspection = data;
                if (data.Timing is { Notes.Count: > 0 } timing)
                {
                    Timing.SetData(timing);
                }
                DrawResult();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            if (_inspectionStop == stop)
            {
                _inspectionStop = null;
            }
        }
    }

    private void Customize_Click(object? sender, RoutedEventArgs e) => CustomizeRequested?.Invoke();
    private void UpdateWidgetInHome_Changed(object? sender, RoutedEventArgs e)
    {
        if (_updatingWidgetSkin)
        {
            return;
        }
        var enabled = UpdateWidgetInHome.IsChecked == true;
        ApplyWidgetSkinVisibility(enabled);
        WidgetSkinRequested?.Invoke(enabled);
    }

    private void ApplyWidgetSkinVisibility(bool enabled)
    {
        NativeWidget.IsVisible = !enabled;
        WidgetSkinHost.IsVisible = enabled;
        UpdateDifficultyChartVisibility();
    }

    internal void SetDifficultyChartVisible(bool visible)
    {
        _showDifficultyChart = visible;
        UpdateDifficultyChartVisibility();
    }

    private void UpdateDifficultyChartVisibility()
    {
        var hasTimeline = CoverDifficulty.HasRc || CoverDifficulty.HasLn;
        var hasMap = _frame?.HasSelectedMap == true;
        var display = MapSkillRadarDisplay.For(CoverBanner.Bounds.Size, WidgetPanel.IsVisible, NativeWidget.IsVisible,
            hasMap, _showDifficultyChart, hasTimeline, _radarModel.HasRadar);
        DifficultyOverArt.IsVisible = display.ShowTimeline;
        InlineSkillRadar.IsVisible = display.ShowInlineRadar;
        ShowSkills.IsVisible = display.ShowSkillsButton;
        ToggleDifficultyChart.IsVisible = display.EnableChartToggle;
        ToggleDifficultyChart.IsEnabled = display.EnableChartToggle;
        ToggleDifficultyChart.Content = UiText.Get(_showDifficultyChart ? "home.hide_difficulty_chart" : "home.show_difficulty_chart");
        SetBannerRadarLayout(display.ShowInlineRadar);
        if (!display.ShowSkillsButton)
        {
            CloseSkillsFlyout();
        }
    }

    private void SetBannerRadarLayout(bool inline)
    {
        var columns = BannerColumns.ColumnDefinitions;
        if (!inline)
        {
            if (columns.Count != 1 || columns[0].Width.GridUnitType != GridUnitType.Star)
            {
                var fullWidth = new ColumnDefinitions();
                fullWidth.Add(new ColumnDefinition(GridLength.Star));
                BannerColumns.ColumnDefinitions = fullWidth;
            }
        }
        else
        {
            var radarWidth = MapSkillRadarDisplay.InlineColumnWidth(CoverBanner.Bounds.Width);
            var needsColumns = columns.Count != 2 || columns[0].Width.GridUnitType != GridUnitType.Star ||
                columns[1].Width.GridUnitType != GridUnitType.Pixel ||
                Math.Abs(columns[1].Width.Value - radarWidth) >= 0.5;
            if (needsColumns)
            {
                var split = new ColumnDefinitions();
                split.Add(new ColumnDefinition(GridLength.Star));
                split.Add(new ColumnDefinition(new GridLength(radarWidth)));
                BannerColumns.ColumnDefinitions = split;
            }
        }

        Grid.SetColumn(InlineSkillRadar, inline ? 1 : 0);
        if (_bannerUsesInlineRadar == inline)
        {
            return;
        }

        _bannerUsesInlineRadar = inline;
        CoverOverlay.Background = inline ? Brush.Parse("#C414121D") : Brush.Parse("#50171419");
        BannerColumns.Margin = inline ? new Thickness(16, 12) : new Thickness(0);
        BannerColumns.ColumnSpacing = inline ? 16 : 0;
        BannerLeft.RowDefinitions = inline
            ? new RowDefinitions { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
            : new RowDefinitions { new RowDefinition(GridLength.Star) };
        Grid.SetRow(SongTitlePlate, 0);
        Grid.SetRow(DifficultyOverArt, inline ? 1 : 0);
        SongTitlePlate.HorizontalAlignment = HorizontalAlignment.Left;
        SongTitlePlate.VerticalAlignment = inline ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        SongTitlePlate.Margin = inline ? new Thickness(0) : new Thickness(8);
        SongTitlePlate.Padding = inline ? new Thickness(0) : new Thickness(8, 4);
        SongTitlePlate.Background = inline ? Brushes.Transparent :
            Brush.Parse("#C818151B");
        SongTitlePlate.CornerRadius = inline ? new CornerRadius(0) : new CornerRadius(4);
        WidgetLabel.IsVisible = !inline;
        SongName.FontSize = inline ? 22 : 21;
        SongMeta.FontSize = inline ? 13 : 12;
        SongMeta.Foreground = inline ? Brush.Parse("#E4DDE9") : null;
        DifficultyOverArt.Margin = inline ? new Thickness(0, 12, 0, 0) : new Thickness(12, 6, 12, 0);
        DifficultyHeader.Margin = inline ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 0, 3);
        DifficultyOverTimeLabel.FontSize = 12;
        RiceLegend.FontSize = inline ? 12 : 11;
        LongNoteLegend.FontSize = inline ? 12 : 11;
        RiceLegend.Foreground = inline ? Brush.Parse("#FFA1AB") : Brush.Parse("#FFF87981");
        LongNoteLegend.Foreground = inline ? Brush.Parse("#FF89C8FF") : Brush.Parse("#FF73B4FF");
        WidgetMetrics.Margin = inline ? new Thickness(16, 0, 16, 8) : new Thickness(12, 6);
        ChartBadgeRow.MinHeight = inline ? 0 : 39;
        InlineSkillRadar.InlineMode = inline;
    }

    private void CloseSkillsFlyout()
    {
        if (ShowSkills.Flyout is { } flyout)
        {
            flyout.IsOpen = false;
        }
    }

    private static string? SelectedChartKey(LocalGameFrame? frame) => frame?.HasSelectedMap == true
        ? string.Join('\u001f', frame.View.Beatmap.Id, frame.BeatmapChecksum, frame.View.Beatmap.Title)
        : null;
    private void ToggleDifficultyChart_Click(object? sender, RoutedEventArgs e)
    {
        SetDifficultyChartVisible(!_showDifficultyChart);
        DifficultyChartVisibilityChanged?.Invoke(_showDifficultyChart);
    }

    private void Widget_Tapped(object? sender, TappedEventArgs e)
    {
        if (_frame?.HasSelectedMap == true &&
            int.TryParse(_frame.View.Beatmap.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            MapRequested?.Invoke(id);
        }
    }
    private async void Details_Click(object? sender, RoutedEventArgs e)
    {
        if (_attempt is { } play && TopLevel.GetTopLevel(this) is Window owner)
        {
            await new ReplayDetailWindow(play).ShowDialog(owner);
        }
    }
}

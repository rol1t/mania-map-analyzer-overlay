using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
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
    private ReplayInspection? _inspection;
    private CancellationTokenSource? _inspectionStop;
    private bool _updatingWidgetSkin;
    private bool _showDifficultyChart = true;
    private static CultureInfo Culture => CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
    internal event Action? CustomizeRequested;
    internal event Action<PracticeCategory>? CategoryRequested;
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
        foreach (var group in Groups)
        {
            group.OpenCategory += category => CategoryRequested?.Invoke(category);
            group.OpenMap += id => MapRequested?.Invoke(id);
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
    }

    private void RefreshSelectedAttempt(bool selectionStateChanged = false)
    {
        var attempt = _context?.Attempts?.LatestFor(_frame, _context.Player);
        if (_attempt != attempt)
        {
            CancelInspection();
            _attempt = attempt;
            _inspection = null;
            Timing.Clear();
            DrawResult();
            InspectVisibleAttempt();
        }
        else if (selectionStateChanged && attempt is null)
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
        ProfileRc.Text = context.Report?.Rc?.Value ?? "—";
        ProfileLn.Text = context.Report?.Ln?.Value ?? "—";
    }

    internal void SetFrame(LocalGameFrame? frame)
    {
        var prior = _frame;
        _frame = frame;
        RefreshSelectedAttempt(selectionStateChanged: (prior?.HasSelectedMap == true) != (frame?.HasSelectedMap == true));
        if (prior?.View.Gameplay.IsPlaying == true && frame?.View.Gameplay.IsPlaying != true)
        {
            InspectVisibleAttempt();
        }
        if (prior?.StatusKey != frame?.StatusKey || prior?.Connected != frame?.Connected || prior?.View.Beatmap != frame?.View.Beatmap ||
            prior?.View.Difficulty != frame?.View.Difficulty || prior?.View.Skills != frame?.View.Skills || prior?.View.Ranks != frame?.View.Ranks ||
            prior?.Artwork != frame?.Artwork || prior?.FileHash != frame?.FileHash || prior?.BeatmapChecksum != frame?.BeatmapChecksum ||
            prior?.View.AnalysisPending != frame?.View.AnalysisPending || frame is null)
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
        SongArt.Artwork = hasMap ? _frame!.Artwork ?? _catalog?.FindArtwork(_frame) : null;
        CoverDifficulty.SetTimelines(hasMap ? difficulty?.RiceTimeline ?? difficulty?.Timeline : null,
            hasMap ? difficulty?.LnTimeline : null);
        RiceLegend.IsVisible = CoverDifficulty.HasRc;
        LongNoteLegend.IsVisible = CoverDifficulty.HasLn;
        UpdateDifficultyChartVisibility();
        DifficultyOverTimeLabel.Text = UiText.Get("home.difficulty_over_time");
        ChartMetrics.IsVisible = hasMap;
        var pending = hasMap && view!.AnalysisPending;
        ChartMetrics.Classes.Set("loading", pending);
        ChartBadgeRow.IsVisible = hasMap;
        PendingChips.IsVisible = pending;
        var overall = view?.Skills.FirstOrDefault(MapChip.IsOverall);
        Msd.Text = overall?.Value?.ToString("0.00", Culture) ?? "—";
        Stars.Text = difficulty?.StarRating?.ToString("0.00", Culture) ?? "—";
        Ln.Text = difficulty?.LnPercent is double ln ? ln.ToString("0.#", Culture) + "%" : "—";
        SetChartDan("rc-dan", RcDan);
        SetChartDan("ln-dan", LnDan);
        var chips = hasMap && !pending ? MapChip.SelectedMap(_frame!).ToArray() : [];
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
        Warmup.SetMaps(PracticeCategory.Warmup, _maps?.Warmup ?? [], _layout.Count, UiText.Get("home.warm_hint"), profileHint, compact, featured, loading);
        var farm = _maps?.Farm;
        var caption = (farm?.MinimumTargetPp ?? _context?.Target?.Pp) is { } minimum
            ? UiText.Format("practice.pp_range_from", minimum.ToString("N0", Culture))
            : _context?.FarmRange.Format(Culture) ?? "";
        var farmEmpty = farm?.Available is { } available ? UiText.Get("practice.pp_range_empty") + " " +
            UiText.Format("practice.pp_range_available", available.Format(Culture)) : empty;
        Farm.SetMaps(PracticeCategory.Farm, farm?.Maps ?? [], _layout.Count, caption, farmEmpty, compact, featured, loading);
        Pass.SetMaps(PracticeCategory.Stretch, _maps?.Pass ?? [], _layout.Count, UiText.Get("home.pass_hint"), profileHint, compact, featured, loading);
    }

    private void DrawResult()
    {
        var play = _attempt;
        var native = play?.Replay?.Source == "etterna";
        ResultTitle.Text = play?.Replay?.Title ?? UiText.Get(_frame?.HasSelectedMap == true ? "home.no_attempt" : "home.select_for_attempt");
        ToolTip.SetTip(ResultTitle, ResultTitle.Text);
        ResultChips.ItemsSource = play is null ? null : MapChip.ForReplay(play).ToArray();
        var stable = play?.StableAccuracy ?? _inspection?.StableAccuracy;
        ResultAccuracy.Text = play is null ? null : ChartHistory.FormatDisplayAccuracy(play, Culture);
        ResultMsd.Text = play?.Msd?.ToString("0.00", Culture) ?? "—";
        var previous = play is null ? null : _context?.Attempts?.PreviousFor(_frame, _context.Player, play);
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
            var achievement = ChartHistory.Achievement(play);
            Outcome.Text = UiText.Get("history." + achievement);
            OutcomeBadge.Background = global::Avalonia.Media.Brush.Parse(achievement switch
            {
                "cleared" => "#325D45",
                "almost" => "#705744",
                "failed" => "#793B47",
                _ => "#494553"
            });
            ToolTip.SetTip(OutcomeBadge, UiText.Format("history." + achievement + "_hint", native ? "93% Wife" : "96% osu!stable"));
        }
        var misses = _inspection?.Counts?.ElementAtOrDefault(5) ?? play?.Judgements?.Miss;
        var stableAccuracyNote = play is null ? null : ChartHistory.FormatStableAccuracyNote(play, Culture, stable);
        var accuracyFact = native ? "Wife" : stableAccuracyNote ?? (stable.HasValue ? "osu!stable" : UiText.Get("history.accuracy_label"));
        ResultFacts.Text = play is null ? "" : string.Join("  ·  ", new[] { accuracyFact,
            misses.HasValue ? $"{UiText.Get("history.miss")} {misses}" : null,
            _inspection?.Timing?.Total.Ur is double ur ? $"{ur.ToString("0", Culture)} UR" : null,
            play.CapturedAt.ToLocalTime().ToString("g", Culture) }.OfType<string>());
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
        DifficultyOverArt.IsVisible = _showDifficultyChart && hasTimeline;
        ToggleDifficultyChart.IsVisible = NativeWidget.IsVisible && _frame?.HasSelectedMap == true;
        ToggleDifficultyChart.IsEnabled = hasTimeline;
        ToggleDifficultyChart.Content = UiText.Get(_showDifficultyChart ? "home.hide_difficulty_chart" : "home.show_difficulty_chart");
    }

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

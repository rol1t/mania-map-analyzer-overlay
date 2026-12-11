using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class ChartHistoryView : UserControl
{
    private const int PageSize = 12;
    private readonly CancellationTokenSource _closed = new();
    private readonly Dictionary<LocalLibrary, Task<Dictionary<string, string>>> _artwork = [];
    private LocalProgressReport? _report;
    private (LocalLibrary Library, string? Player, int? Keys) _scope;
    private ProgressChart[] _matches = [];
    private ProgressChart? _selected;
    private int _chartPage, _attemptPage;
    private bool _updating;
    private HistorySort _chartSort;
    private HistorySort _attemptSort;
    private CultureInfo Culture => CultureInfo.GetCultureInfo(UiText.CurrentLanguage);

    public ChartHistoryView()
    {
        InitializeComponent();
        Localize();
    }

    internal void Stop() => _closed.Cancel();

    internal void SetReport(LocalProgressReport? report, LocalLibrary library, string? player, int? keys)
    {
        var scope = (library, player, keys);
        var previous = _selected?.Identity;
        if (_scope != scope)
        {
            previous = null;
            _chartPage = _attemptPage = 0;
            _updating = true;
            Search.Text = "";
            _updating = false;
        }
        _scope = scope;
        _report = report;
        _selected = previous is null ? null : report?.Charts.FirstOrDefault(c => c.Identity == previous);
        Find();
        LoadArt();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LoadArt();
    }

    private async void LoadArt()
    {
        if (_closed.IsCancellationRequested || _report is null || TopLevel.GetTopLevel(this) is null)
        {
            return;
        }
        var library = _scope.Library;
        if (_artwork.ContainsKey(library))
        {
            return;
        }
        var token = _closed.Token;
        var load = Task.Run(() => HistoryArtwork.Load(library, token), token);
        _artwork.Add(library, load);
        try
        {
            await load;
            if (library == _scope.Library && !token.IsCancellationRequested)
            {
                Draw();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal void Localize()
    {
        Search.PlaceholderText = UiText.Get("progress.search");
        Recent.Content = T("recent");
        Highest.Content = T("highest");
        Frequent.Content = T("frequent");
        Back.Content = "‹  " + UiText.Get("progress.charts");
        AutomationProperties.SetName(Sort, T("sort"));
        foreach (var (button, key) in new[] { (Previous, "previous"), (Next, "next") })
        {
            AutomationProperties.SetName(button, T(key));
            ToolTip.SetTip(button, T(key));
        }
        Draw();
    }

    private static string T(string key) => UiText.Get("history." + key);
    private void Search_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_updating && Cards is not null && _selected is null)
        {
            _chartPage = 0;
            Find();
        }
    }

    private void Sort_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || Cards is null || Sort.SelectedIndex < 0)
        {
            return;
        }
        if (_selected is null)
        {
            _chartSort = (HistorySort)Sort.SelectedIndex;
            _chartPage = 0;
            Find();
        }
        else
        {
            _attemptSort = (HistorySort)Sort.SelectedIndex;
            _attemptPage = 0;
            Draw();
        }
    }

    private void Find()
    {
        _matches = ChartHistory.Find(_report?.Charts ?? [], Search.Text, _chartSort);
        Draw();
    }

    private void Draw()
    {
        var chart = _selected;
        _updating = true;
        Sort.SelectedIndex = (int)(chart is null ? _chartSort : _attemptSort);
        Frequent.IsVisible = Search.IsVisible = chart is null;
        Back.IsVisible = chart is not null;
        _updating = false;
        var count = chart?.Attempts.Count ?? _matches.Length;
        var last = ChartHistory.LastPage(count, PageSize);
        ref var page = ref (chart is null ? ref _chartPage : ref _attemptPage);
        page = Math.Clamp(page, 0, last);
        var skip = page * PageSize;
        Heading.Text = chart?.Title ?? (count == 0 ? T("empty") : UiText.Format("history.chart_count", count));
        Cards.ItemsSource = chart is null ? _matches.Skip(skip).Take(PageSize).Select(c => MakeCard(c, null)).ToArray() :
            ChartHistory.OrderAttempts(chart, _attemptSort).Skip(skip).Take(PageSize).Select(p => MakeCard(chart, p)).ToArray();
        PageInfo.Text = UiText.Format("history.page", page + 1, last + 1, count);
        Previous.IsEnabled = page > 0;
        Next.IsEnabled = page < last;
        Pager.IsVisible = count > 0;
    }

    private HistoryCard MakeCard(ProgressChart chart, Play? attempt)
    {
        var latest = chart.Attempts[0];
        var play = attempt ?? chart.BestPass ?? latest;
        var stamp = play.Replay!;
        var date = (attempt ?? latest).CapturedAt.ToLocalTime().ToString("g", Culture);
        var chips = new List<HistoryChip>();
        var level = ChartHistory.Achievement(play);
        var target = stamp.Source == "etterna" ? "93% Wife" : "96% osu!stable";
        chips.Add(new(T(level), level switch
        {
            "cleared" => "#325D45",
            "almost" => "#705744",
            "failed" => "#793B47",
            _ => "#494553"
        },
            UiText.Format("history." + level + "_hint", target)));
        if (attempt is not null && ChartHistory.RepeatedFailure(chart, play))
        {
            chips.Add(new(T("too_hard"), "#61454E", T("too_hard_hint")));
        }
        chips.AddRange(MapChip.ForReplay(play).Select(chip => new HistoryChip(chip.Label, chip.Fill, chip.Hint)));
        if (play.VerifiedDan?.Value is { } dan)
        {
            chips.Add(new(dan, "#534655", T("dan")));
        }
        string? art = null;
        if (_artwork.TryGetValue(_scope.Library, out var load) && load.IsCompletedSuccessfully)
        {
            load.Result.TryGetValue(stamp.ChartHash, out art);
        }
        var metrics = new List<string>();
        if ((attempt is null ? chart.BestMsd : play.Msd) is double msd)
        {
            metrics.Add(attempt is null ? UiText.Format("history.best", msd.ToString("0.00", Culture)) : $"{msd.ToString("0.00", Culture)} MSD");
        }
        metrics.Add(attempt is null ? UiText.Format("history.attempt_count", chart.Attempts.Count) :
            string.Join(" · ", new[] { ChartHistory.FormatDisplayAccuracy(play, Culture), ChartHistory.FormatStableAccuracyNote(play, Culture) }
                .OfType<string>()));
        var context = attempt is null ? UiText.Format("history.latest", date) : UiText.PlayProviderLabel(play.Provider);
        var title = attempt is null ? chart.Title : date;
        return new(chart, attempt, title, string.Join("   ·   ", metrics), context, chips, art);
    }

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HistoryCard card })
        {
            return;
        }
        if (card.Attempt is { } play && TopLevel.GetTopLevel(this) is Window owner)
        {
            var window = new ReplayDetailWindow(play);
            await window.ShowDialog(owner);
        }
        else if (card.Attempt is null)
        {
            _selected = card.Chart;
            _attemptSort = _chartSort == HistorySort.HighestMsd ? HistorySort.HighestMsd : HistorySort.Recent;
            _attemptPage = 0;
            Draw();
            Scroller.ScrollToHome();
        }
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        _selected = null;
        Draw();
        Scroller.ScrollToHome();
    }

    private void Previous_Click(object? sender, RoutedEventArgs e) => Move(-1);
    private void Next_Click(object? sender, RoutedEventArgs e) => Move(1);

    private void Move(int delta)
    {
        if (_selected is null)
        {
            _chartPage += delta;
        }
        else
        {
            _attemptPage += delta;
        }
        Draw();
        Scroller.ScrollToHome();
    }

    private sealed record HistoryChip(string Label, string Fill, string Hint);
    private sealed record HistoryCard(ProgressChart Chart, Play? Attempt, string Title, string Metrics, string Context,
        IReadOnlyList<HistoryChip> Chips, string? Artwork)
    {
        public string Accessible => string.Join(" · ", new[] { Title, Metrics, Context }.Concat(Chips.Select(chip => chip.Label)));
    }
}

using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using Play = ManiaMapAnalyzerOverlay.Avalonia.Services.PlayMsdHistory.PlayResult;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class ReplayDetailWindow : Window
{
    private const int MissPageSize = 12;
    private readonly CancellationTokenSource _closed = new();
    private ReplayBreakdown? _data;
    private int _missPage;
    private static CultureInfo Culture => CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
    private static string T(string key) => UiText.Get("history." + key);
    private static string F(string key, params object?[] values) => UiText.Format("history." + key, values);

    public ReplayDetailWindow()
    {
        InitializeComponent();
        SummaryGrid.SizeChanged += (_, e) => SummaryGrid.Columns = e.NewSize.Width < 590 ? 2 : 4;
        Closed += (_, _) => _closed.Cancel();
    }

    internal ReplayDetailWindow(Play play) : this()
    {
        var stamp = play.Replay!;
        var native = stamp.Source == "etterna";
        Title = T("details");
        MapTitle.Text = stamp.Title;
        ReplayChips.ItemsSource = MapChip.ForReplay(play).ToArray();
        Context.Text = string.Join(" · ", stamp.Player, play.CapturedAt.ToLocalTime().ToString("g", Culture));
        var achievement = ChartHistory.Achievement(play);
        Outcome.Text = T(achievement);
        OutcomeBadge.Background = Brush.Parse(achievement switch
        {
            "cleared" => "#325D45",
            "almost" => "#705744",
            "failed" => "#793B47",
            _ => "#494553"
        });
        ToolTip.SetTip(OutcomeBadge, F(achievement + "_hint", native ? "93% Wife" : "96% osu!stable"));
        AccLabel.Text = AccuracyHeader.Text = T("accuracy_label");
        Accuracy.Text = ChartHistory.FormatDisplayAccuracy(play, Culture);
        AccNote.Text = native ? "Wife" : ChartHistory.FormatStableAccuracyNote(play, Culture) ?? "";
        Msd.Text = play.Msd?.ToString("0.00", Culture) ?? "—";
        Dan.Text = string.Join(" · ", new[] { play.VerifiedDan?.Value, UiText.PlayProviderLabel(play.Provider) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        MissLabel.Text = MissHeader.Text = T("miss");
        ComboLabel.Text = T("combo_label");
        Status.Text = T("loading");
        PlotTitle.Text = T("offset_plot");
        HandsTitle.Text = T("hands");
        LaneSection.Header = T("lanes");
        LaneHeader.Text = T("lane");
        NoteHeader.Text = T("note_count");
        OffsetHeader.Text = T("offset_ms");
        ToolTip.SetTip(Ur, T("ur_hint"));
        AutomationProperties.SetName(Plot, PlotTitle.Text);
        AutomationProperties.SetName(Before, T("previous_note"));
        AutomationProperties.SetName(After, T("next_note"));
        Plot.SelectionChanged += note => Selection.Text = note is null || _data is null ? T("point_hint") :
            string.Join("   ·   ", FormatPosition(note.Position, _data.Beats, true), F("key", note.Lane + 1),
                note.OffsetMs is double offset ? F("signed_ms", Signed(offset)) : T("miss_single"));
        Opened += async (_, _) =>
        {
            var token = _closed.Token;
            try
            {
                var inspection = await Task.Run(() => ReplayInspection.LoadAsync(play, token), token);
                if (!token.IsCancellationRequested)
                {
                    ShowResult(inspection, native, play);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        };
    }

    private void ShowResult(ReplayInspection inspection, bool native, Play play)
    {
        Status.Text = T(inspection.Message);
        if (inspection.Counts is { Length: 6 } counts)
        {
            string[] labels = native ? ["W1", "W2", "W3", "W4", "W5"] : ["MAX", "300", "200", "100", "50"];
            Counts.ItemsSource = labels.Select((label, i) => new Pair(label, counts[i].ToString("N0", Culture),
                Brush.Parse(native ? "#D5D1DA" : ReplayJudgementPalette.ForOsu(i)))).ToArray();
            Counts.IsVisible = true;
            MissCount.Text = counts[5].ToString("N0", Culture);
            MissCount.Foreground = Brush.Parse(native ? "#F5F2F7" : ReplayJudgementPalette.ForOsu(5));
            if (!native && inspection.StableAccuracy is double stable)
            {
                AccNote.Text = play.Replay?.Source == "lazer"
                    ? ChartHistory.FormatStableAccuracyNote(play, Culture, stable) ?? ""
                    : F("stable_acc", stable.ToString("0.00%", Culture));
            }
        }
        Combo.Text = inspection.Combo is int combo ? combo.ToString("N0", Culture) + "×" : "—";
        if (inspection.Timing is not { } data)
        {
            return;
        }
        _data = data;
        Body.IsVisible = true;
        Status.IsVisible = false;
        PlotSource.Text = T("source_" + inspection.Message);
        ToolTip.SetTip(PlotBadge, Status.Text);
        AutomationProperties.SetHelpText(PlotBadge, Status.Text);
        var all = data.Total;
        Ur.Text = Number(all.Ur);
        Mean.Text = F("mean", Signed(all.MeanMs));
        Samples.Text = F("hits", all.Notes - all.Misses);
        Selection.Text = T("point_hint");
        Plot.SetData(data);
        InputsHint.Text = T(native ? "native_accuracy" : "osu_accuracy") + " " + T("layout");
        Hands.IsVisible = data.Lanes.Length > 1;
        HandsTitle.Text = T(Hands.IsVisible ? "hands" : "lanes");
        Hands.ItemsSource = new[] { Row(T("left"), data.Left), Row(T("right"), data.Right) };
        var rows = new List<InputRow>();
        for (var i = 0; i < data.Lanes.Length; i++)
        {
            var name = F("key", i + 1);
            if (data.Lanes.Length == 4)
            {
                name += " · " + T(i is 0 or 3 ? "middle" : "index");
            }
            else if (data.Lanes.Length % 2 == 1 && i == data.Lanes.Length / 2)
            {
                name += " · " + T("center");
            }
            rows.Add(Row(name, data.Lanes[i]));
        }
        Inputs.ItemsSource = rows;
        MissSection.Header = F("misses", data.Misses.Count);
        MissNote.Text = data.Misses.Count == 0 ? T("no_misses") : inspection.Message == "estimated" ? T("estimate_misses") : "";
        MissNote.IsVisible = !string.IsNullOrEmpty(MissNote.Text);
        DrawMisses();
        if (data.PracticeWindow is int w)
        {
            Advice.Text = F("practice", FormatPosition(w * data.WindowSize, data.Beats), FormatPosition((w + 1) * data.WindowSize, data.Beats));
        }
        Advice.IsVisible = !string.IsNullOrWhiteSpace(Advice.Text);
    }

    private sealed record Pair(string Label, string Value, IBrush Foreground);
    private sealed record InputRow(string Name, string Accuracy, string Notes, string Misses, string Ur, string Offset, string ShortDetails)
    {
        public string TimingHint => $"UR {Ur}   ·   " + F("mean", Offset);
    }
    private static InputRow Row(string name, InputAccuracy? stats) => stats is null ? new(name, "—", "—", "—", "—", "—", "") :
        new(name, stats.Percent.ToString("0.00", Culture) + "%", stats.Notes.ToString("N0", Culture), stats.Misses.ToString("N0", Culture),
            Number(stats.Ur), Signed(stats.MeanMs), F("notes", stats.Notes, stats.Misses));

    private static string Number(double? value) => value?.ToString("0.0", Culture) ?? "—";
    private static string Signed(double? value) => value?.ToString("+0.0;-0.0;0.0", Culture) ?? "—";

    internal static string FormatPosition(double position, bool beats, bool precise = false)
    {
        if (beats)
        {
            return F("beat", position.ToString("0.##", Culture));
        }
        var time = TimeSpan.FromSeconds(position);
        return $"{(int)time.TotalMinutes}:{time.Seconds:00}" + (precise ? $".{time.Milliseconds:000}" : "");
    }

    private void DrawMisses()
    {
        if (_data is not { } data)
        {
            return;
        }
        var count = data.Misses.Count;
        var last = ChartHistory.LastPage(count, MissPageSize);
        _missPage = Math.Clamp(_missPage, 0, last);
        Misses.ItemsSource = data.Misses.Skip(_missPage * MissPageSize).Take(MissPageSize)
            .Select(n => new Pair(FormatPosition(n.Position, data.Beats, true), F("key", n.Lane + 1), Brushes.Gainsboro)).ToArray();
        MissPager.IsVisible = last > 0;
        MissPage.Text = F("page", _missPage + 1, last + 1, count);
        Before.IsEnabled = _missPage > 0;
        After.IsEnabled = _missPage < last;
    }
    private void Before_Click(object? sender, RoutedEventArgs e)
    {
        _missPage--;
        DrawMisses();
    }
    private void After_Click(object? sender, RoutedEventArgs e)
    {
        _missPage++;
        DrawMisses();
    }
}

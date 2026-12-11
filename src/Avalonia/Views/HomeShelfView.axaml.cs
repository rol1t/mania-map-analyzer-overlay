using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class HomeShelfView : UserControl
{
    private HomeShelfSelection _selection = new();
    private PracticeCategory _category;
    private double _coverSize;
    private bool _featureFirst;
    private string? _cardLanguage;
    private bool _settingClearedFilter;
    private (PracticeSuggestion Map, double CoverSize)[] _shownCards = [];
    internal event Action<PracticeCategory>? OpenCategory;
    internal event Action<int>? OpenMap;
    internal event Action<PracticeCategory, bool>? ClearedFilterChanged;

    public HomeShelfView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => SetStrip(Classes.Contains("strip"));
    }

    internal void SetStrip(bool strip)
    {
        Classes.Set("strip", strip);
        var count = LoadingCards.IsVisible ? LoadingCards.ItemCount : Cards.ItemCount;
        var cardWidth = (Bounds.Width - 20) / (strip ? Math.Max(1, count) : 1);
        Classes.Set("wrapSkills", cardWidth < 340);
    }

    internal void SetMaps(PracticeCategory category, IEnumerable<PracticeSuggestion> maps, int count, string caption,
        string empty, bool compact, bool featureFirst, bool loading, bool excludeCleared = false)
    {
        if (_category != category || GroupIcon.Data is null)
        {
            GroupIcon.Data = Geometry.Parse(category switch
            {
                PracticeCategory.Farm => "M2,16 L8,9 12,12 18,5 14,5 14,3 22,3 22,11 20,11 20,7 12,15 8,12 4,18 Z",
                PracticeCategory.FirstPass => "M4,2 L6,2 6,3 Q10,1 14,3 Q17,5 21,2 L21,14 Q17,17 13,14 Q10,12 6,15 L6,22 4,22 Z",
                _ => "M13,1 Q15,6 12,10 Q15,9 16,6 Q22,12 19,17 Q17,22 11,22 Q4,22 4,15 Q4,10 8,7 Q7,11 9,12 Q13,7 13,1 Z"
            });
        }
        _category = category;
        _coverSize = compact ? 30 : 34;
        _featureFirst = featureFirst;
        Heading.Text = UiText.Get(category switch
        {
            PracticeCategory.FirstPass => "home.pass",
            PracticeCategory.Farm => "practice.value",
            _ => "practice.warmup"
        });
        Caption.Text = caption;
        ExcludeCleared.IsVisible = category is PracticeCategory.Warmup or PracticeCategory.FirstPass;
        ExcludeCleared.Content = UiText.Get("home.exclude_cleared");
        ToolTip.SetTip(ExcludeCleared, UiText.Get("home.exclude_cleared_hint"));
        _settingClearedFilter = true;
        ExcludeCleared.IsChecked = excludeCleared;
        _settingClearedFilter = false;
        More.Content = UiText.Get("home.more");
        AutomationProperties.SetName(More, More.Content + " · " + Heading.Text);
        var roll = UiText.Format("home.reroll", Heading.Text);
        ToolTip.SetTip(Dice, roll);
        AutomationProperties.SetName(Dice, roll);
        Empty.Text = empty;
        _selection.Update(maps, count);
        LoadingCards.IsVisible = loading;
        Cards.IsVisible = !loading;
        if (loading)
        {
            var covers = Enumerable.Range(0, count).Select(i => _featureFirst && i == 0 ? 44 : _coverSize).ToArray();
            if (LoadingCards.ItemsSource is not double[] prior || !covers.SequenceEqual(prior))
            {
                LoadingCards.ItemsSource = covers;
            }
            AutomationProperties.SetName(LoadingCards, UiText.Get("home.loading"));
        }
        Draw();
    }

    internal void Reset() => _selection = new();
    private void More_Click(object? sender, RoutedEventArgs e) => OpenCategory?.Invoke(_category);
    private void ExcludeCleared_Changed(object? sender, RoutedEventArgs e)
    {
        if (!_settingClearedFilter && _category is PracticeCategory.Warmup or PracticeCategory.FirstPass)
        {
            ClearedFilterChanged?.Invoke(_category, ExcludeCleared.IsChecked == true);
        }
    }
    private void Dice_Click(object? sender, RoutedEventArgs e)
    {
        _selection.Roll();
        Draw();
    }

    private void Draw()
    {
        var culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
        var cards = _selection.Visible.Select((map, index) => (Map: map, CoverSize: _featureFirst && index == 0 ? 44 : _coverSize)).ToArray();
        if (_cardLanguage != culture.Name || !_shownCards.SequenceEqual(cards))
        {
            _cardLanguage = culture.Name;
            _shownCards = cards;
            Cards.ItemsSource = cards.Select(card => PracticeMapCardData.From(card.Map, culture, card.CoverSize)).ToArray();
        }
        Dice.IsEnabled = _selection.CanRoll;
        Empty.IsVisible = cards.Length == 0 && !LoadingCards.IsVisible;
        SetStrip(Classes.Contains("strip"));
    }

    private void Map_Click(object? sender, EventArgs e)
    {
        if (sender is PracticeMapCard { DataContext: PracticeMapCardData { OnlineId: > 0 } card })
        {
            OpenMap?.Invoke(card.OnlineId);
        }
    }
}

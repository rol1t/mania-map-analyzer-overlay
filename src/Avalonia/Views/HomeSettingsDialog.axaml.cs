using Avalonia.Controls;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class HomeSettingsDialog : Window
{
    private readonly LauncherSettings _settings;
    private readonly Action _changed;
    private readonly IReadOnlyList<LauncherAccent> _colors = LauncherAccent.Choices;
    private bool _loading = true;

    public HomeSettingsDialog() : this(new(), () => { }) { }

    internal HomeSettingsDialog(LauncherSettings settings, Action changed)
    {
        _settings = settings;
        _changed = changed;
        InitializeComponent();
        Title = UiText.Get("home.customize");
        PresetLabel.Text = UiText.Get("home.layout");
        BlockLabel.Text = UiText.Get("home.blocks");
        ShelfLabel.Text = UiText.Get("progress.practice");
        CountLabel.Text = UiText.Get("home.count");
        AccentLabel.Text = UiText.Get("launcher.accent");
        Done.Content = UiText.Get("home.done");
        Reset.Content = UiText.Get("home.reset");
        Map.Content = UiText.Get("home.selected");
        Replay.Content = UiText.Get("home.last");
        Profile.Content = UiText.Get("home.profile");
        Warm.Content = UiText.Get("practice.warmup");
        Farm.Content = UiText.Get("practice.value");
        Pass.Content = UiText.Get("home.pass");
        Presets.ItemsSource = Enum.GetValues<HomePreset>().Select(p => UiText.Get("home.preset_" + p.ToString().ToLowerInvariant())).ToArray();
        Count.ItemsSource = new[] { 1, 2, 3 };
        Accent.ItemsSource = new[] { UiText.Get("home.app_accent") }.Concat(_colors.Select(c => c.Label)).ToArray();
        foreach (var box in new[] { Map, Replay, Profile, Warm, Farm, Pass, First })
        {
            box.IsCheckedChanged += (_, _) => Edit();
        }
        Count.SelectionChanged += (_, _) => Edit();
        Accent.SelectionChanged += (_, _) => Edit();
        Populate();
    }

    private void Populate()
    {
        _loading = true;
        var layout = _settings.CurrentHomeLayout();
        Presets.SelectedIndex = (int)_settings.HomePreset;
        Map.IsChecked = layout.Widget;
        Replay.IsChecked = layout.Replay;
        Profile.IsChecked = layout.Profile;
        Warm.IsChecked = layout.Warmup;
        Farm.IsChecked = layout.Farm;
        Pass.IsChecked = layout.Pass;
        First.Content = UiText.Get(_settings.HomePreset == HomePreset.Board ? "home.maps_left" : "home.maps_first");
        First.IsChecked = layout.MapsFirst;
        Count.SelectedItem = layout.Count;
        Accent.SelectedIndex = Array.FindIndex(_colors.ToArray(), c => c.Id == layout.Accent) + 1;
        _loading = false;
    }

    private void Edit()
    {
        if (_loading || Count.SelectedItem is not int count)
        {
            return;
        }
        _settings.HomeLayouts[_settings.HomePreset.ToString()] = new HomeLayout
        {
            Widget = Map.IsChecked == true,
            Replay = Replay.IsChecked == true,
            Profile = Profile.IsChecked == true,
            Warmup = Warm.IsChecked == true,
            Farm = Farm.IsChecked == true,
            Pass = Pass.IsChecked == true,
            Count = count,
            MapsFirst = First.IsChecked == true,
            Accent = _colors.ElementAtOrDefault(Accent.SelectedIndex - 1)?.Id
        };
        _changed();
    }

    private void Preset_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Presets.SelectedIndex >= 0)
        {
            _settings.HomePreset = (HomePreset)Presets.SelectedIndex;
            Populate();
            _changed();
        }
    }

    private void Reset_Click(object? sender, RoutedEventArgs e)
    {
        _settings.HomeLayouts.Remove(_settings.HomePreset.ToString());
        Populate();
        _changed();
    }
    private void Done_Click(object? sender, RoutedEventArgs e) => Close();
}

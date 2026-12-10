using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using ManiaMapAnalyzerOverlay.Avalonia.Models;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class FarmTargetEditor : UserControl
{
    private readonly PpSliderScale _scale = new();
    private FarmTarget _target = FarmTarget.Default;
    private bool _syncing;
    internal event Action<FarmTarget>? TargetChanged;
    internal FarmTarget Target => _target with { Pp = (int)Math.Round(TargetPp.Value ?? _target.Pp) };

    public FarmTargetEditor()
    {
        InitializeComponent();
        TargetPp.ValueChanged += NumberChanged;
        PpSlider.ValueChanged += SliderChanged;
        Display(FarmTarget.Default);
    }

    internal void Localize()
    {
        PpCaption.Text = UiText.Get("practice.farm_target_pp");
        var culture = CultureInfo.GetCultureInfo(UiText.CurrentLanguage);
        TargetPp.NumberFormat = culture.NumberFormat;
    }

    internal void Display(FarmTarget target, int? maximumPp = null)
    {
        _syncing = true;
        try
        {
            TargetPp.Maximum = maximumPp ?? PpRange.InputMaximum;
            _target = target;
            TargetPp.Value = target.Pp;
            PpSlider.Maximum = Position(TargetPp.Maximum);
            SyncSliders();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void NumberChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_syncing || e.NewValue is null)
        {
            return;
        }
        _syncing = true;
        try
        {
            SyncSliders();
        }
        finally
        {
            _syncing = false;
        }
        TargetChanged?.Invoke(Target);
    }

    private void SliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        if (_scale.ConvertBack(e.NewValue, typeof(decimal), null, CultureInfo.InvariantCulture) is decimal pp)
        {
            TargetPp.Value = Math.Clamp(pp, TargetPp.Minimum, TargetPp.Maximum);
        }
    }

    private void SyncSliders() => PpSlider.Value = Position(Target.Pp);

    private double Position(decimal value) => (double)_scale.Convert(value, typeof(double), null, CultureInfo.InvariantCulture);
}

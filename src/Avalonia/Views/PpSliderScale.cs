using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed class PpSliderScale : IValueConverter
{
    // Half the track covers targets up to 500 pp. The rest reaches 2,000 and then 10,000 pp.
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal pp when pp <= 500 => (double)pp,
        decimal pp when pp <= 2000 => 500 + (double)(pp - 500) / 5,
        decimal pp => 800 + (double)(pp - 2000) / 40,
        _ => BindingOperations.DoNothing
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double position || !double.IsFinite(position))
        {
            return BindingOperations.DoNothing;
        }

        var pp = position switch
        {
            <= 500 => position,
            <= 800 => 500 + (position - 500) * 5,
            _ => 2000 + (position - 800) * 40
        };
        return (decimal)Math.Round(pp);
    }
}

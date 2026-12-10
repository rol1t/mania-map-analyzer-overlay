using System.Globalization;

namespace ManiaMapAnalyzerOverlay.Core.Analysis;

public static class PlaybackModifiers
{
    // Stable can store the base speed mod alongside its audio variant.
    public static string Label(double? rate, string? mods)
    {
        if (rate is not > 0 || !double.IsFinite(rate.Value))
        {
            return string.Empty;
        }
        var standard = rate switch
        {
            1 => "NM",
            0.75 => "HT",
            1.5 => "DT",
            _ => null
        };
        var speed = standard ?? rate.Value.ToString("0.####", CultureInfo.InvariantCulture) + "×";
        if (string.IsNullOrWhiteSpace(mods) || mods == "NM")
        {
            return speed;
        }
        var tokens = mods.ToUpperInvariant().Split([',', '+', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (standard == "DT" && tokens.Contains("NC"))
        {
            speed = "NC";
        }
        else if (standard == "HT" && tokens.Contains("DC"))
        {
            speed = "DC";
        }
        var others = tokens.Where(token => token is not ("NM" or "DT" or "NC" or "HT" or "DC")).Distinct();
        return string.Join(" ", speed == "NM" && others.Any() ? others : others.Prepend(speed));
    }
}

namespace ManiaMapAnalyzerOverlay.Avalonia.Models;

// In MinaCalc order: Stream, Jumpstream, Handstream, Stamina, JackSpeed, Chordjack, Technical.
internal sealed record EtternaScoreSsr(double Wife, double Overall, double[] Skills)
{
    internal const int SkillCount = 7;
    internal bool IsValid => Wife is > 0 and <= 1 && double.IsFinite(Overall) && Overall > 0 &&
        Skills is { Length: SkillCount } && Skills.All(x => double.IsFinite(x) && x >= 0);
}

using System.Text.Json;
using ManiaMapAnalyzerOverlay.Application;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal sealed class CustomWidgetPreview(OverlayPresentationService presentation, OverlayPresetCatalog presets)
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private string? _document;

    internal string BuildDocument() => _document ??= BuildBaseDocument();

    internal static string ApplyStylesheetScript(string css) => $"window.__applyCustomSkinPreview({JsonSerializer.Serialize(css)});";

    private string BuildBaseDocument()
    {
        var scripts = presentation.BuildCustomPreviewScripts();
        var fit = presets.ReadRuntimeAsset("custom-skin-preview.js")
            ?? throw new FileNotFoundException("The custom skin preview script is missing.");
        var sample = JsonSerializer.Serialize(CreateSample(), _jsonOptions);
        var script = $$"""
            <script>
            {{scripts.SetupScript}}
            {{scripts.ObserverScript}}
            window.__overlayRenderViewState({{sample}}, true);
            {{fit}}
            </script>
            </body>
            """;
        return presentation.ReadTrackerDocument().Replace("</body>", script, StringComparison.Ordinal);
    }

    private static OverlayViewState CreateSample() => new()
    {
        Version = 1,
        BeatmapId = "skin-preview",
        Beatmap = new()
        {
            Id = "skin-preview",
            Artist = "Aster Vale",
            Title = UiText.Get("custom_skin.preview_map"),
            Mapper = "Mio",
            Version = "Afterglow",
            BpmLabel = "185"
        },
        Difficulty = new()
        {
            Keys = 4,
            LnPercent = 14.2,
            ChartRate = 0.95,
            StarRating = 4.82,
            StarRatingAlgorithm = "Companella",
            MsdProvider = "MinaCalc",
            PerformanceMsd = 18.3,
            PerformanceAccuracy = 0.9768,
            PerformanceRate = 1,
            PerformanceProvider = "MinaCalc",
            PerformanceDan = new()
            {
                Value = "Reform 5+"
            },
            PerformanceAccuracyTimeline = [new(0, 0.96), new(20000, 0.982), new(45000, 0.974), new(70000, 0.981), new(95000, 0.9768)],
            RiceTimeline = MakeTimeline(0.5, 2.9, 3.1, 2.2, 4.4, 3.3, 2.8, 4.5, 3.2, 2.1, 3, 0.8),
            LnTimeline = MakeTimeline(0, 0.5, 1.7, 1.1, 2.5, 1.9, 0.4, 1.4, 2.7, 1.3, 0.6, 0)
        },
        Skills =
        [
            new() { Id = "skills.overall", Label = "Overall", Value = 21.42 },
            new() { Id = "skills.technical", Label = "Technical", Value = 20.17 },
            new() { Id = "skills.jumpstream", Label = "Jumpstream", Value = 19.2 },
            new() { Id = "skills.stream", Label = "Stream", Value = 18.83 },
            new() { Id = "skills.handstream", Label = "Handstream", Value = 16.24 },
            new() { Id = "skills.stamina", Label = "Stamina", Value = 13.37 },
            new() { Id = "skills.chordjack", Label = "Chordjack", Value = 12.43 },
            new() { Id = "skills.jackspeed", Label = "JackSpeed", Value = 11.71 }
        ],
        Ranks =
        [
            new() { SystemId = "rc-dan", Value = "Reform 6+", NumericValue = 6.21, IsPrimary = true },
            new() { SystemId = "ln-dan", Value = "LN 4+" }
        ]
    };

    private static DifficultyTimelineSnapshot MakeTimeline(params double[] values) => new()
    {
        Points = values.Select((value, index) => new DifficultyTimelinePoint { TimeMs = index * 8500, Value = value }).ToArray()
    };
}

using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;

namespace ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;

internal sealed class LocalClientSelection(Action<LocalGameFrame> publish, LocalLibrary library)
{
    private readonly object _gate = new();
    private LocalGameFrame? _external;
    private LocalGameFrame? _lazer;
    private LocalGameFrame? _displayed;
    private bool _lazerAttached;
    private bool _preferStable;
    private long _version;
    private bool ExternalAllowsProbe => _external is { Connected: false } or { View.GameClient: "stable" } ||
        _external is null && library == LocalLibrary.OsuMania;

    public bool CanProbe()
    {
        lock (_gate)
        {
            return ExternalAllowsProbe && !_lazerAttached;
        }
    }

    public bool TryAttach()
    {
        lock (_gate)
        {
            if (!ExternalAllowsProbe || _lazerAttached)
            {
                return false;
            }
            _lazerAttached = true;
            return true;
        }
    }

    public void Detach()
    {
        lock (_gate)
        {
            _lazerAttached = false;
            _lazer = null;
            PublishActive();
        }
    }

    public void PublishExternal(LocalGameFrame frame)
    {
        lock (_gate)
        {
            if (frame.View.GameClient == "stable" && (frame.View.Gameplay.IsPlaying == true ||
                frame.HasSelectedMap && (_external?.HasSelectedMap != true || _external.View.Beatmap.Id != frame.View.Beatmap.Id)))
            {
                _preferStable = true;
            }
            _external = frame;
            PublishActive();
        }
    }

    public void PublishLazer(LocalGameFrame frame)
    {
        lock (_gate)
        {
            if (_lazerAttached && frame.Connected)
            {
                if (frame.View.Gameplay.IsPlaying == true ||
                    frame.HasSelectedMap && _lazer is { HasSelectedMap: true } previous && previous.View.Beatmap.Id != frame.View.Beatmap.Id)
                {
                    _preferStable = false;
                }
                _lazer = frame;
                PublishActive();
            }
        }
    }

    private void PublishActive()
    {
        var stableChart = _external is { Connected: true, View.GameClient: "stable", StatusKey: not "practice.stable_menu" };
        var frame = stableChart && _lazer?.View.Gameplay.IsPlaying != true &&
            (_preferStable || _external?.View.Gameplay.IsPlaying == true) ? _external : _lazer ?? _external;
        if (frame is not null && !SameFrame(_displayed, frame))
        {
            _displayed = frame;
            publish(frame with
            {
                View = frame.View with
                {
                    Version = ++_version
                }
            });
        }
    }

    private static bool SameFrame(LocalGameFrame? left, LocalGameFrame right) => ReferenceEquals(left, right) ||
        left is not null && left.Connected == right.Connected && left.StatusKey == right.StatusKey &&
        left.FileHash == right.FileHash && left.BeatmapChecksum == right.BeatmapChecksum && left.Artwork == right.Artwork &&
        left.ModSettingsKey == right.ModSettingsKey && left.ConditionsKnown == right.ConditionsKnown &&
        left.PersonalPlayer == right.PersonalPlayer &&
        (left.View with
        {
            Version = 0
        }) == (right.View with
        {
            Version = 0
        });
}

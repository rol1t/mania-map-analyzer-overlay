using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.LocalClients;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public sealed class PracticeCover : Image
{
    public static readonly StyledProperty<string?> ArtworkProperty =
        AvaloniaProperty.Register<PracticeCover, string?>(nameof(Artwork));

    private bool _attached;
    private int _generation;
    private Bitmap? _image;

    public string? Artwork
    {
        get => GetValue(ArtworkProperty);
        set => SetValue(ArtworkProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        RefreshImage();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        RefreshImage();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ArtworkProperty)
        {
            RefreshImage();
        }
    }

    private async void RefreshImage()
    {
        var revision = ++_generation;
        Source = null;
        _image?.Dispose();
        _image = null;
        if (!_attached || Artwork is not { Length: > 0 } path)
        {
            return;
        }
        try
        {
            var bitmap = await Task.Run(() => ReadThumbnail(path));
            if (revision != _generation)
            {
                bitmap?.Dispose();
                return;
            }
            _image = bitmap;
            Source = bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            AppLogger.Debug("Reading local practice artwork", ex.Message);
        }
    }

    private static Bitmap? ReadThumbnail(string path)
    {
        using var file = LocalChartArtwork.Open(path);
        return file is null ? null : Bitmap.DecodeToWidth(file, 450);
    }
}

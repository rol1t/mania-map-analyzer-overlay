using System.Globalization;
using System.Text;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private async void ExportLog_Click(object? sender, RoutedEventArgs e)
    {
        ExportLogButton.IsEnabled = false;
        try
        {
            if (!File.Exists(AppLogger.LogPath))
            {
                await InfoAsync(L("log.export"), L("log.missing"));
                return;
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = L("log.export"),
                SuggestedFileName = $"mania-analyzer-{stamp}.log",
                DefaultExtension = "log",
                FileTypeChoices = [new FilePickerFileType(L("log.file_type")) { Patterns = ["*.log"] }]
            });
            if (file is null || _isClosing)
            {
                return;
            }

            using (file)
            {
                var path = file.TryGetLocalPath();
                var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                if (path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(AppLogger.LogPath), comparison))
                {
                    await InfoAsync(L("log.export"), L("log.choose_another"));
                    return;
                }

                var snapshot = await Task.Run(() => AppLogger.ReadExportSnapshot(AppLogger.LogPath));
                await using (var destination = await file.OpenWriteAsync())
                await using (var writer = new StreamWriter(destination, Encoding.UTF8))
                {
                    destination.SetLength(0);
                    await writer.WriteAsync(snapshot);
                }
            }

            _model?.SetStatus(L("log.exported"));
        }
        catch (Exception exception)
        {
            AppLogger.Error(L("log.export_failed"), exception);
        }
        finally
        {
            if (!_isClosing)
            {
                ExportLogButton.IsEnabled = StorageProvider.CanSave;
            }
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;

namespace ManiaMapAnalyzerOverlay.Avalonia.Platform;

internal static class WidgetPngClipboard
{
    public static async Task CopyAsync(IClipboard clipboard, byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        var transfer = new BitmapTransfer(new Bitmap(stream));
        await clipboard.SetDataAsync(transfer);
        await clipboard.FlushAsync();
    }

    // Keep the bitmap alive while Windows can still request its clipboard formats.
    private sealed class BitmapTransfer(Bitmap bitmap) : IDataTransfer, IAsyncDataTransfer
    {
        private readonly DataTransferItem[] _items = [DataTransferItem.Create(DataFormat.Bitmap, bitmap)];
        private Bitmap? _bitmap = bitmap;

        public IReadOnlyList<DataFormat> Formats { get; } = [DataFormat.Bitmap];

        IReadOnlyList<IDataTransferItem> IDataTransfer.Items => _items;

        IReadOnlyList<IAsyncDataTransferItem> IAsyncDataTransfer.Items => _items;

        public void Dispose()
        {
            Interlocked.Exchange(ref _bitmap, null)?.Dispose();
        }
    }
}

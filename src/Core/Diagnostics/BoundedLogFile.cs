using System.Text;

namespace ManiaMapAnalyzerOverlay.Core.Diagnostics;

public static class BoundedLogFile
{
    public const int MaximumBytes = 8 * 1024 * 1024;
    private const int RetainedBytes = MaximumBytes / 2;
    private const int MaximumEntryChars = 64 * 1024;
    private static readonly Mutex _writers = new(false, "ManiaMapAnalyzerOverlay.LogWriter");

    public static void Append(string path, string entry)
    {
        if (entry.Length > MaximumEntryChars)
        {
            var end = char.IsHighSurrogate(entry[MaximumEntryChars - 1]) ? MaximumEntryChars - 1 : MaximumEntryChars;
            entry = string.Concat(entry.AsSpan(0, end), " … [truncated]", Environment.NewLine);
        }

        var bytes = Encoding.UTF8.GetBytes(entry);
        // The launcher and updater may write to the same file from different processes.
        try
        {
            if (!_writers.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("Timed out waiting to write the application log.");
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous writer exited. This thread now owns the mutex.
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (stream.Length > MaximumBytes - bytes.Length)
            {
                KeepRecentLines(stream);
            }

            stream.Seek(0, SeekOrigin.End);
            stream.Write(bytes);
        }
        finally
        {
            _writers.ReleaseMutex();
        }
    }

    private static void KeepRecentLines(FileStream stream)
    {
        // Read only the tail, even when upgrading a multi-gigabyte log. Starting
        // just before the retained range lets us keep its first line if complete.
        var tail = new byte[RetainedBytes + 1];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        var newline = Array.IndexOf(tail, (byte)'\n');
        var retained = newline >= 0 ? tail.AsSpan(newline + 1) : ReadOnlySpan<byte>.Empty;
        stream.Position = 0;
        stream.Write(retained);
        stream.SetLength(retained.Length);
    }
}

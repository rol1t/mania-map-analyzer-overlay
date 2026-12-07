using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DiagnosticsDebug = global::System.Diagnostics.Debug;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

/// <summary>
/// Small process-wide logger used by the desktop shell and its infrastructure
/// services. Logging must never become a second source of failures, therefore
/// file-write errors are sent to the debugger and never escape the logger.
/// </summary>
public static partial class AppLogger
{
    private const int ExportByteLimit = 2 * 1024 * 1024;
    private static readonly object _sync = new();

    public static event EventHandler<AppLogEntry>? ErrorRaised;

    public static string LogPath => Path.Combine(AppPaths.DataDirectory, "application.log");

    internal static string ReadExportSnapshot(string path)
    {
        lock (_sync)
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var offset = Math.Max(0, stream.Length - ExportByteLimit);
            stream.Position = offset;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (offset > 0)
            {
                reader.ReadLine();
            }

            return TrackerKeyPattern().Replace(reader.ReadToEnd(), "[redacted]");
        }
    }

    [GeneratedRegex(@"\bmt_[^\s\x22'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackerKeyPattern();

    public static void Debug(string operation, string message) => Write("DEBUG", operation, message, null, false);

    public static void Info(string operation, string message) => Write("INFO", operation, message, null, false);

    public static void Warning(string operation, string message, Exception? exception = null) =>
        Write("WARN", operation, message, exception, false);

    public static void Error(string operation, Exception exception, bool userVisible = true) =>
        Write("ERROR", operation, exception.Message, exception, userVisible);

    public static void Error(string operation, string message, bool userVisible = true) =>
        Write("ERROR", operation, message, null, userVisible);

    private static void Write(
        string level,
        string operation,
        string message,
        Exception? exception,
        bool userVisible)
    {
        var entry = new AppLogEntry(DateTimeOffset.Now, level, operation, message, exception, userVisible);
        var details = exception is null ? message : exception.ToString();
        var line = $"[{entry.Timestamp:O}] [{level}] [{operation}] {details}{Environment.NewLine}";

        try
        {
            lock (_sync)
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(LogPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch (Exception loggingException)
        {
            DiagnosticsDebug.WriteLine($"Could not write application log: {loggingException}");
            DiagnosticsDebug.WriteLine(line);
        }

        if (level == "ERROR" || (level == "WARN" && exception is not null))
        {
            try
            {
                ErrorRaised?.Invoke(null, entry);
            }
            catch (Exception notificationException) { DiagnosticsDebug.WriteLine($"Error notification failed: {notificationException}"); }
        }
    }
}

public sealed class AppLogEntry : EventArgs
{
    public AppLogEntry(
        DateTimeOffset timestamp,
        string level,
        string operation,
        string message,
        Exception? exception,
        bool userVisible)
    {
        Timestamp = timestamp;
        Level = level;
        Operation = operation;
        Message = message;
        Exception = exception;
        UserVisible = userVisible;
    }

    public DateTimeOffset Timestamp
    {
        get;
    }
    public string Level
    {
        get;
    }
    public string Operation
    {
        get;
    }
    public string Message
    {
        get;
    }
    public Exception? Exception
    {
        get;
    }
    public bool UserVisible
    {
        get;
    }
}

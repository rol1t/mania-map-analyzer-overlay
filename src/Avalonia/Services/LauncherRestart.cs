using System.Diagnostics;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class LauncherRestart
{
    internal const string SourceChangedArgument = "--after-source-change";
    internal const string ReadySignal = "ready";
    private static Process? _nextInstance;

    internal static ProcessStartInfo CreateStartInfo(string executable, string entryPoint)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(Path.GetFullPath(entryPoint));
        }
        start.ArgumentList.Add(SourceChangedArgument);
        return start;
    }

    internal static void Prepare(Action saveSource)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the launcher executable.");
        var start = CreateStartInfo(executable, Environment.GetCommandLineArgs()[0]);
        var next = Process.Start(start) ?? throw new InvalidOperationException("Could not start the launcher.");
        try
        {
            saveSource();
            _nextInstance = next;
        }
        catch
        {
            // EOF cancels the waiting instance before it reads settings or starts any services.
            using (next)
            {
                next.StandardInput.Close();
            }
            throw;
        }
    }

    internal static void Complete()
    {
        if (_nextInstance is not { } next)
        {
            return;
        }

        _nextInstance = null;
        using (next)
        using (var input = next.StandardInput)
        {
            input.WriteLine(ReadySignal);
        }
    }
}

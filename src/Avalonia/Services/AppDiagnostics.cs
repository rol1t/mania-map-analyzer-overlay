using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace ManiaMapAnalyzerOverlay.Avalonia.Services;

internal static class AppDiagnostics
{
    internal static void RegisterProcessHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLogger.Error("Unhandled application exception", $"Terminating={e.IsTerminating}. {Describe(e.ExceptionObject as Exception)}", userVisible: false);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            foreach (var exception in e.Exception.Flatten().InnerExceptions)
            {
                if (exception is HttpRequestException or IOException)
                {
                    AppLogger.Warning("Unobserved background I/O", Describe(exception));
                }
                else
                {
                    AppLogger.Error("Unobserved background task", Describe(exception), userVisible: false);
                }
            }
        };
    }

    internal static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (OperatingSystem.IsWindows() && IsWebView2ResizeRejection(e.Exception))
        {
            // Avalonia posts composition size changes to the dispatcher. WebView2 can
            // reject a queued resize during teardown. A live overlay still has its
            // independent document and frame watchdogs.
            AppLogger.Warning("WebView2 compositor resize", "The controller rejected a queued resize (0x8007139F).");
            e.Handled = true;
            return;
        }

        AppLogger.Error("Unhandled Avalonia dispatcher exception", Describe(e.Exception), userVisible: false);
    }

    internal static bool IsWebView2ResizeRejection(Exception exception) =>
        exception is COMException { HResult: unchecked((int)0x8007139F), StackTrace: { } stack } &&
        stack.Contains("ICoreWebView2CompositionController.GetRootVisualTarget()", StringComparison.Ordinal) &&
        stack.Contains("Avalonia.Controls.Win.WebView2.WebView2CompAdapter.SizeChangedCore(", StringComparison.Ordinal);

    internal static string Describe(Exception? exception) => exception is null ? "Unknown exception." :
        $"{exception.GetType().FullName}{Environment.NewLine}{new StackTrace(exception, fNeedFileInfo: false)}";
}

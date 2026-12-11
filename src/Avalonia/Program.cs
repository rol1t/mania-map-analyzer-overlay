using System;
using System.Runtime.InteropServices;
using Avalonia;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (PracticeCalibrationDiagnostics.TryRun(args, out var diagnosticExitCode))
            {
                return diagnosticExitCode;
            }

            if (args.Length == 2 &&
                string.Equals(args[0], "--verify-runtime-package", StringComparison.Ordinal))
            {
                var assembly = typeof(RuntimeAssetDeployment).Assembly;
                RuntimeAssetDeployment.DeployEmbeddedRuntimeAssets(assembly, args[1]);
                if (RuntimeAssetDeployment.DeployEmbeddedUpdater(
                        assembly,
                        System.IO.Path.Combine(args[1], "tools")) is null)
                {
                    throw new InvalidOperationException("The launcher does not contain its updater helper.");
                }

                return 0;
            }

            if (args is [DesktopStartupCheck.Argument or DesktopStartupCheck.LazerRatingArgument or "--diagnostic-profile", var verificationDirectory])
            {
                AppPaths.UseDataDirectory(verificationDirectory);
            }

            AppDiagnostics.RegisterProcessHandlers();
            AppLogger.Info("Application startup",
                $"Application={typeof(Program).Assembly.GetName().Version}; OS={RuntimeInformation.OSDescription}; " +
                $"ProcessArchitecture={RuntimeInformation.ProcessArchitecture}; OSArchitecture={RuntimeInformation.OSArchitecture}; " +
                $"Runtime={RuntimeInformation.FrameworkDescription}; Avalonia={typeof(AppBuilder).Assembly.GetName().Version}; " +
                $"WebView={typeof(global::Avalonia.Controls.NativeWebView).Assembly.GetName().Version}.");
            RuntimeAssetDeployment.Initialize();
            var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return exitCode;
        }
        catch (Exception exception)
        {
            AppLogger.Error("Starting application", exception);
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

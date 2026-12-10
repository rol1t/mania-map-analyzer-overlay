using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Presentation;
using ManiaMapAnalyzerOverlay.Avalonia.Services;
using ManiaMapAnalyzerOverlay.Avalonia.ViewModels;
using ManiaMapAnalyzerOverlay.Avalonia.Views;

namespace ManiaMapAnalyzerOverlay.Avalonia;

public partial class App : global::Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += AppDiagnostics.OnDispatcherUnhandledException;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(),
                DesktopCheck = desktop.Args is [DesktopStartupCheck.Argument or DesktopStartupCheck.LazerRatingArgument, _]
                    ? new DesktopStartupCheck(desktop) : null,
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

}

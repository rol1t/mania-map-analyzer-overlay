using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly SettingsStore _settingsStore;
    private string _status;
    private bool _isRunning;
    private string? _gameClient;

    public MainViewModel()
    {
        _settingsStore = new SettingsStore();
        Settings = _settingsStore.Load();
        _status = UiText.Get("tracker.waiting_lazer");
    }

    public LauncherSettings Settings
    {
        get;
    }

    public string Status
    {
        get
        {
            return _status;
        }

        private set
        {
            SetProperty(ref _status, value);
        }
    }

    public bool IsRunning
    {
        get
        {
            return _isRunning;
        }

        private set
        {
            SetProperty(ref _isRunning, value);
        }
    }

    public string ActiveGameClient => UiText.Format("launcher.active_client", _gameClient switch
    {
        "stable" => "osu!stable",
        "lazer" => "osu!lazer",
        "etterna" => "Etterna",
        _ => "—"
    });

    internal void SetActiveGameClient(string? client)
    {
        if (!string.Equals(_gameClient, client, StringComparison.Ordinal))
        {
            _gameClient = client;
            RefreshActiveGameClientLabel();
        }
    }

    internal void RefreshActiveGameClientLabel() => OnPropertyChanged(nameof(ActiveGameClient));

    public void SaveSettings()
    {
        _settingsStore.Save(Settings);
    }
    public void SetStatus(string message, bool running = false)
    {
        Status = message;
        IsRunning = running;
    }
}

using Avalonia.Interactivity;
using Avalonia.Threading;
using ManiaMapAnalyzerOverlay.Avalonia.Features.Analysis;
using ManiaMapAnalyzerOverlay.Avalonia.Models;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class MainWindow
{
    private SetupWork? _setupWork;
    private bool _setupOpen;
    private IDisposable? _pendingFarmTargetSave;
    private string[] SetupFolders => _model?.Settings.Setup?.Folders ?? [];

    private async void InitialSetup_Click(object? sender, RoutedEventArgs e) => await ShowInitialSetupAsync();

    private async Task ShowInitialSetupAsync()
    {
        if (_setupOpen || _isClosing || _model is not { } model)
        {
            return;
        }

        _setupOpen = true;
        try
        {
            var draft = model.Settings.SetupDraft ?? (model.Settings.Setup is { } setup
                ? setup with
                {
                    Step = SetupStep.Data,
                    Preparation = SetupPreparationChoice.None,
                    FarmTarget = model.Settings.CurrentFarmTarget
                }
                : new()
                {
                    AnalyzePlays = true,
                    Player = model.Settings.ReplayPlayerName,
                    FarmTarget = model.Settings.CurrentFarmTarget
                });
            var work = _setupWork ??= new(RunSetupPreparationAsync);
            var oldSetup = model.Settings.Setup;
            var oldPlayer = model.Settings.ReplayPlayerName;
            var oldTarget = model.Settings.CurrentFarmTarget;
            if (work.Running)
            {
                draft = draft with
                {
                    Step = SetupStep.Preparation,
                    Preparation = SetupPreparationChoice.Started
                };
            }
            var dialog = new SetupWizard(draft, work, SaveInitialSetup);
            await dialog.ShowDialog(this);
            if (_isClosing || model.Settings.Setup == oldSetup && model.Settings.CurrentFarmTarget == oldTarget)
            {
                return;
            }

            InvalidateHomeCatalog();
            ProgressView.ApplyInitialSetup(model.Settings.Setup, model.Settings.CurrentFarmTarget);
            if (_localSession is not null)
            {
                if (oldSetup?.AutomaticHistory != model.Settings.Setup?.AutomaticHistory ||
                    oldSetup?.AnalyzePlays != model.Settings.Setup?.AnalyzePlays ||
                    oldSetup?.Player != model.Settings.Setup?.Player || oldPlayer != model.Settings.ReplayPlayerName)
                {
                    await StartLocalSessionAsync();
                }
                await ProgressView.LoadAsync(model.Settings.ReplayPlayerName);
                RefreshHome();
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Opening initial setup", exception.Message, exception);
            if (!_isClosing)
            {
                await InfoAsync(L("setup.title"), L("setup.work_error"));
            }
        }
        finally
        {
            _setupOpen = false;
        }
    }

    private bool SaveInitialSetup(InitialSetup draft, bool complete)
    {
        var model = _model!;
        var settings = model.Settings;
        var before = (settings.Setup, settings.SetupDraft, settings.ReplayPlayerName, settings.FarmTarget);
        if (complete)
        {
            if (draft.AnalyzePlays && !string.IsNullOrWhiteSpace(draft.Player))
            {
                settings.ReplayPlayerName = draft.Player;
            }
            settings.Setup = draft.Complete(settings.Setup?.AutomaticHistory);
            settings.FarmTarget = settings.Setup.FarmTarget ?? settings.FarmTarget;
            settings.SetupDraft = null;
        }
        else
        {
            // Closing the wizard saves its place. Subsequent starts can open
            // that draft from Settings without presenting the dialog again.
            settings.Setup = settings.Setup is { ShowOnLaunch: true } setup ? setup with
            {
                ShowOnLaunch = false
            } : settings.Setup;
            settings.SetupDraft = draft;
        }
        try
        {
            model.SaveSettings();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            (settings.Setup, settings.SetupDraft, settings.ReplayPlayerName, settings.FarmTarget) = before;
            AppLogger.Warning("Saving initial setup", exception.Message, exception);
            return false;
        }
    }

    private void ChangeFarmTarget(FarmTarget target)
    {
        if (_model is not { } model)
        {
            return;
        }
        model.Settings.FarmTarget = target;
        _pendingFarmTargetSave?.Dispose();
        _pendingFarmTargetSave = DispatcherTimer.RunOnce(SaveFarmTarget, TimeSpan.FromMilliseconds(250));
    }

    private void SaveFarmTarget()
    {
        if (_pendingFarmTargetSave is null || _model is not { } model)
        {
            return;
        }
        _pendingFarmTargetSave.Dispose();
        _pendingFarmTargetSave = null;
        try
        {
            model.SaveSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warning("Saving the PP and accuracy target", exception.Message, exception);
            model.SetStatus(L("setup.save_error"), model.IsRunning);
        }
    }

    private async Task RunSetupPreparationAsync(InitialSetup draft, IProgress<SetupPreparationStatus> progress, CancellationToken token)
    {
        try
        {
            await using var page = CreateLazerCalculationPage(SetupBrowserHost);
            await Task.Run(() => SetupPreparation.RunAsync(draft, page.CalculateAsync, progress, token), token);
        }
        finally
        {
            if (!_isClosing)
            {
                _localSession?.RefreshHistory();
                if (draft.PrepareMaps)
                {
                    InvalidateHomeCatalog();
                    ProgressView.ReloadPracticeCatalog();
                }
                await ProgressView.LoadAsync(_model?.Settings.ReplayPlayerName);
                RefreshHome();
            }
        }
    }
}

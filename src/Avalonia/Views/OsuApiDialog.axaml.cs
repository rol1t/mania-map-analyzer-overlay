using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ManiaMapAnalyzerOverlay.Avalonia.Infrastructure.Lazer;
using ManiaMapAnalyzerOverlay.Avalonia.Services;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class OsuApiDialog : Window
{
    private readonly CancellationTokenSource _closed = new();
    private readonly OsuScoreCredentials? _saved;

    public OsuApiDialog()
    {
        InitializeComponent();
        Title = UiText.Get("tracker.osu_api");
        Instructions.Text = UiText.Get("tracker.osu_api_help");
        AccountButton.Content = UiText.Get("tracker.osu_api_account");
        UserIdBox.Watermark = UiText.Get("tracker.osu_api_user_id");
        ClientIdBox.Watermark = "Client ID";
        SecretBox.Watermark = "Client Secret";
        CancelButton.Content = UiText.Get("tracker.key_cancel");
        SaveButton.Content = UiText.Get("tracker.key_save");
        _saved = OsuScoreCredentials.Read();
        if (_saved is not null)
        {
            UserIdBox.Text = _saved.UserId.ToString(CultureInfo.InvariantCulture);
            ClientIdBox.Text = _saved.ClientId.ToString(CultureInfo.InvariantCulture);
            SecretBox.Watermark = UiText.Get("tracker.osu_api_secret_saved");
        }
    }

    private async void Account_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri("https://osu.ppy.sh/home/account/edit#new-oauth-application"));
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Opening osu! OAuth settings", "Could not open the system browser.", exception);
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var secret = SecretBox.Text;
        if (string.IsNullOrWhiteSpace(secret) && _saved is not null &&
            string.Equals(ClientIdBox.Text?.Trim(), _saved.ClientId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            secret = _saved.ClientSecret;
        }

        if (OsuScoreCredentials.Parse(UserIdBox.Text, ClientIdBox.Text, secret) is not { } credentials)
        {
            ShowError("tracker.osu_api_invalid");
            return;
        }

        SaveButton.IsEnabled = false;
        ErrorText.IsVisible = false;
        var cancellationToken = _closed.Token;
        try
        {
            using var client = new OsuSubmittedScoreClient(credentials);
            await client.ValidateAsync(cancellationToken);
            await Task.Run(credentials.Save, cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                Close(true);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            AppLogger.Warning("Configuring osu! API", $"Validation or storage failed ({exception.GetType().Name}).");
            ShowError("tracker.osu_api_failed");
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                SaveButton.IsEnabled = true;
            }
        }
    }

    private void ShowError(string key)
    {
        ErrorText.Text = UiText.Get(key);
        ErrorText.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);

    protected override void OnClosed(EventArgs e)
    {
        _closed.Cancel();
        _closed.Dispose();
        base.OnClosed(e);
    }
}

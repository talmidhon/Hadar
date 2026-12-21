using Hadar.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Hadar.App;

// Self update: a quiet banner when a newer version exists, and a replacement of the program folder after verification.
public sealed partial class MainWindow
{
    private static readonly Version AppVersion = typeof(MainWindow).Assembly.GetName().Version!;
    private readonly CancellationTokenSource _lifetime = new();
    private UpdateService? _updates;
    private string? _whatsNew;
    private bool _updating;

    private async Task StartUpdatesAsync()
    {
        var command = Environment.GetCommandLineArgs();
        var root = UpdateService.PortableRoot();
        try
        {
            if (root is not null) await HandleStartupAsync(command, root);
            _updates = new UpdateService(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, root, AppVersion);
            _updates.Http.DefaultRequestHeaders.UserAgent.ParseAdd("Hadar/" + AppVersion);
            // A development run has nowhere to install an update, so it asks only when a test feed is set.
            if (root is null && Environment.GetEnvironmentVariable("HADAR_FEED") is null) return;
            var release = await _updates.CheckAsync(_lifetime.Token);
            if (release is null || _lifetime.IsCancellationRequested) return;
            var offer = release.For(AppVersion);
            AppCard.Severity = offer.Critical ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
            AppCard.Title = string.IsNullOrWhiteSpace(offer.Title) ? "יש גרסה חדשה" : offer.Title;
            AppCard.Message = string.IsNullOrWhiteSpace(offer.Message) ? "גרסה " + offer.Version.TrimStart('v') : offer.Message;
            _whatsNew = offer.WhatsNew;
            WhatsNewButton.Visibility = string.IsNullOrWhiteSpace(_whatsNew) ? Visibility.Collapsed : Visibility.Visible;
            AppCard.IsOpen = true;
        }
        catch (Exception) when (!_lifetime.IsCancellationRequested) { /* a failed check never disturbs the program */ }
    }

    // What the new copy does right after an update, and the leftovers of the old one.
    private async Task HandleStartupAsync(string[] command, string root)
    {
        var ack = Array.IndexOf(command, "--update-ack");
        if (ack >= 0 && ack + 1 < command.Length)
        {
            // Tells the helper that the new version really opened, so it does not roll back.
            var path = Path.GetFullPath(command[ack + 1]);
            var allowed = Path.Combine(root, ".updates") + Path.DirectorySeparatorChar;
            if (path.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).StartsWith("started-"))
            {
                await File.WriteAllTextAsync(path + ".tmp", "UI loaded");
                File.Move(path + ".tmp", path, true);
            }
        }
        var download = Array.IndexOf(command, "--delete-download");
        if (download >= 0 && download + 2 < command.Length && int.TryParse(command[download + 2], out var extractor))
        {
            try { await DownloadFile.RemoveAsync(command[download + 1], root, extractor, _lifetime.Token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        }
        var error = Path.Combine(root, ".updates", "update-error.log");
        if (File.Exists(error))
        {
            ProblemBar.Message = "העדכון לא הושלם. נסה שוב.";
            ProblemBar.IsOpen = true;
            try { File.Move(error, Path.ChangeExtension(error, ".previous.log"), true); } catch (IOException) { }
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                // Right after an update the helper may still need the previous version.
                if (ack >= 0) await Task.Delay(TimeSpan.FromSeconds(15), _lifetime.Token);
                FolderPackage.CleanUpdates(root);
                PortableAppUpdate.CleanHelpers();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        });
    }

    private async void WhatsNew_Click(object sender, RoutedEventArgs args)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, FlowDirection = FlowDirection.RightToLeft, Title = "מה חדש",
            Content = new ScrollViewer { Content = new TextBlock { Text = _whatsNew, TextWrapping = TextWrapping.Wrap } },
            CloseButtonText = "סגור", RequestedTheme = Root.ActualTheme
        };
        await dialog.ShowAsync();
    }

    private async void AppUpdate_Click(object sender, RoutedEventArgs args)
    {
        if (_updates is null || _updating) return;
        _updating = true;
        AppUpdateButton.IsEnabled = false;
        AppProgress.Visibility = Visibility.Visible;
        try
        {
            var progress = new Progress<TransferProgress>(p => { AppProgress.IsIndeterminate = p.Total is null; AppProgress.Value = p.Percent; });
            await _updates.UpdateAsync(progress, _lifetime.Token);
        }
        catch (Exception) when (!_lifetime.IsCancellationRequested)
        {
            _updating = false;
            AppProgress.Visibility = Visibility.Collapsed;
            AppUpdateButton.IsEnabled = true;
            AppCard.Severity = InfoBarSeverity.Error;
            AppCard.Message = "ההורדה נכשלה. נסה שוב.";
            return;
        }
        // The helper waits for this process to end, swaps the folder and opens the new version.
        _lifetime.Cancel();
        Close();
        Application.Current.Exit();
    }
}

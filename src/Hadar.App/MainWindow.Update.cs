using Hadar.Core;
using Microsoft.UI.Xaml;

namespace Hadar.App;

// What the shared window needs to know about Hadar: settings, refresh, update and report.
public sealed partial class MainWindow
{
    private static readonly string? PortableRoot = PortableUpdate.Root();
    private static readonly string DataFolder = AppSettings.Folder(PortableRoot);
    internal static readonly LogFile Log = new(Path.Combine(DataFolder, "hadar.log"), AppIdentity.App, PortableRoot ?? AppContext.BaseDirectory);
    private readonly UpdateService _updates = new(CreateClient(), AppIdentity.App, Log.Write);
    private readonly PortableUpdate _replacement = new(AppIdentity.App, Log.Write);
    private AppSettings _settings = AppSettings.Load(DataFolder);

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new NetTrace(Log, new HttpClientHandler())) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Hadar/" + AppIdentity.App.Version);
        return http;
    }

    LogFile IShellHost.Log => Log;
    MenuChoices IShellHost.Choices => new(_settings.AutoUpdate, _settings.Beta, _settings.DebugUntil, _settings.AutoTried);
    bool IShellHost.Busy => _busy;
    bool IShellHost.CanInstall => PortableRoot is not null;

    bool IShellHost.Save(MenuChoices choices)
    {
        var settings = _settings with { AutoUpdate = choices.AutoUpdate, Beta = choices.Beta, DebugUntil = choices.DebugUntil, AutoTried = choices.AutoTried };
        try { settings.Save(DataFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("שמירת ההגדרות נכשלה", ex);
            Shell.ShowProblem(Say("problem.save", ("reason", ex.Message)));
            return false;
        }
        var trials = settings.Beta != _settings.Beta;
        _settings = settings;
        if (trials)
        {
            if (_current is not null) ShowHome();
            BuildHome();
        }
        return true;
    }

    Task IShellHost.RefreshAsync()
    {
        RefreshStates();
        return Shell.CheckUpdateAsync();
    }

    async Task<AppRelease?> IShellHost.FindUpdateAsync(CancellationToken token)
    {
#if !DEBUG
        // A development run has nowhere to install an update.
        if (PortableRoot is null) return null;
#endif
        _updates.Beta = _settings.Beta;
        return await _updates.CheckAsync(token);
    }

    void IShellHost.OnUpdating(bool started)
    {
        _busy = started;
        Tiles.IsHitTestVisible = Rows.IsHitTestVisible = !started;
    }

    Task IShellHost.InstallUpdateAsync(IProgress<double> progress, CancellationToken token) => _replacement.UpdateAsync(_updates, PortableRoot!, progress, token);

    string IShellHost.CreateReport() => FaultReport.Create(DataFolder, AppIdentity.App, Log,
    [
        ("Portable", PortableRoot is not null), ("Programs", string.Join(", ", _tiles.Where(t => t.Installed).Select(t => t.App.Id))),
        ("Active fixes", string.Join(", ", _states.Where(s => s.Value == FixState.On).Select(s => s.Key))),
        ("Automatic update", _settings.AutoUpdate), ("Trial versions", _settings.Beta), ("Language", Texts.Current.Language),
    ]);
}

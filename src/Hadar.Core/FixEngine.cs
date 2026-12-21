using System.Diagnostics;
using System.Text.Json;

namespace Hadar.Core;

public enum FixState { Off, On }

/// <summary>Thrown when a program that must be closed is still running.</summary>
public sealed class AppRunningException(IReadOnlyList<string> apps) : Exception("Close the program first: " + string.Join(", ", apps))
{
    public IReadOnlyList<string> Apps { get; } = apps;
}

/// <summary>What was replaced by a fix, so it can be put back exactly.</summary>
public sealed class BackupEntry
{
    public string File { get; init; } = "";
    public string Section { get; init; } = "";
    public string Key { get; init; } = "";
    public string? PreviousLine { get; init; }
}

/// <summary>Applies and undoes fixes. Every change keeps a copy of the file and a record for exact undo.</summary>
public sealed class FixEngine
{
    private const int MaxFileBackups = 20;
    private readonly string _dataDirectory;
    private readonly Func<string, string> _expand;
    private readonly Func<string, bool> _isRunning;

    public FixEngine(string dataDirectory, Func<string, string>? expand = null, Func<string, bool>? isRunning = null)
    {
        _dataDirectory = dataDirectory;
        _expand = expand ?? Environment.ExpandEnvironmentVariables;
        _isRunning = isRunning ?? (name => Process.GetProcessesByName(name).Length > 0);
    }

    private string StatePath => Path.Combine(_dataDirectory, "state.json");

    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hadar");

    /// <summary>A fix with no detection paths is always offered.</summary>
    public bool IsInstalled(Fix fix) =>
        fix.Detect.Length == 0 || fix.Detect.Any(path => { var full = _expand(path); return File.Exists(full) || Directory.Exists(full); });

    /// <summary>The program is offered when one of its paths exists.</summary>
    public bool IsInstalled(AppInfo app) =>
        app.Detect.Length == 0 || app.Detect.Any(path => { var full = _expand(path); return File.Exists(full) || Directory.Exists(full); });

    /// <summary>The program's own executable, used only to read its icon. Null when not found.</summary>
    public string? FindExecutable(AppInfo app) =>
        app.Detect.Select(_expand).FirstOrDefault(path => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path));

    public IReadOnlyList<string> RunningApps(Fix fix) => fix.CloseApps.Where(_isRunning).ToList();

    public FixState GetState(Fix fix)
    {
        foreach (var action in fix.Actions)
        {
            var path = _expand(action.File);
            if (!File.Exists(path)) return FixState.Off;
            var text = ConfigText.Parse(File.ReadAllBytes(path));
            if (text.GetValue(action.Section, action.Key) != action.Value) return FixState.Off;
        }
        return fix.Actions.Length > 0 ? FixState.On : FixState.Off;
    }

    public void Apply(Fix fix)
    {
        EnsureClosed(fix);
        var entries = new List<BackupEntry>();
        foreach (var action in fix.Actions)
        {
            var path = _expand(action.File);
            var existed = File.Exists(path);
            var text = ConfigText.Parse(existed ? File.ReadAllBytes(path) : null);
            var result = text.Set(action.Section, action.Key, action.Value);
            if (!result.Changed) continue;
            if (existed) CopyBackup(path);
            WriteAtomic(path, text.ToBytes());
            entries.Add(new BackupEntry { File = path, Section = action.Section, Key = action.Key, PreviousLine = result.PreviousLine });
        }

        // Nothing changed means it was already applied; keep the older record so undo still restores the original.
        if (entries.Count == 0) return;
        var state = LoadState();
        state[fix.Id] = entries;
        SaveState(state);
    }

    public void Undo(Fix fix)
    {
        EnsureClosed(fix);
        var state = LoadState();
        if (state.Remove(fix.Id, out var entries) && entries.Count > 0)
        {
            foreach (var entry in Enumerable.Reverse(entries))
            {
                if (!File.Exists(entry.File)) continue;
                var text = ConfigText.Parse(File.ReadAllBytes(entry.File));
                if (!text.Restore(entry.Section, entry.Key, entry.PreviousLine)) continue;
                CopyBackup(entry.File);
                WriteAtomic(entry.File, text.ToBytes());
            }
        }
        else
        {
            // Applied outside this app: go back to the program's own default.
            foreach (var action in fix.Actions.Where(a => a.Default.Length > 0))
            {
                var path = _expand(action.File);
                if (!File.Exists(path)) continue;
                var text = ConfigText.Parse(File.ReadAllBytes(path));
                if (!text.CommentOut(action.Section, action.Key, action.Default)) continue;
                CopyBackup(path);
                WriteAtomic(path, text.ToBytes());
            }
        }
        SaveState(state);
    }

    private void EnsureClosed(Fix fix)
    {
        var running = RunningApps(fix);
        if (running.Count > 0) throw new AppRunningException(running);
    }

    private void CopyBackup(string path)
    {
        var folder = Path.Combine(_dataDirectory, "backups");
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        File.Copy(path, Path.Combine(folder, $"{stamp}-{Path.GetFileName(path)}"), overwrite: true);
        foreach (var old in new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.Name).Skip(MaxFileBackups))
        {
            try { old.Delete(); } catch (IOException) { /* An old backup in use is not a reason to fail. */ }
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, Path.GetFileName(path) + ".hadar-tmp");
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    private Dictionary<string, List<BackupEntry>> LoadState()
    {
        try
        {
            if (!File.Exists(StatePath)) return [];
            return JsonSerializer.Deserialize(File.ReadAllText(StatePath), HadarJson.Default.DictionaryStringListBackupEntry) ?? [];
        }
        catch (JsonException) { return []; }
    }

    private void SaveState(Dictionary<string, List<BackupEntry>> state)
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(state, HadarJson.Default.DictionaryStringListBackupEntry));
    }
}

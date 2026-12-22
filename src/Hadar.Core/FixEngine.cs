using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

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
    private readonly IReadOnlyList<ShortcutFolder> _shortcutFolders;
    /// <summary>Shortcuts already read. Opening each one is slow (the antivirus scans it), so an unchanged file is not read again.</summary>
    private readonly ConcurrentDictionary<string, (DateTime Written, long Length, ShortcutFile? File)> _knownShortcuts = new(StringComparer.OrdinalIgnoreCase);

    public FixEngine(string dataDirectory, Func<string, string>? expand = null, Func<string, bool>? isRunning = null, IReadOnlyList<ShortcutFolder>? shortcutFolders = null)
    {
        _dataDirectory = dataDirectory;
        _expand = expand ?? Environment.ExpandEnvironmentVariables;
        _shortcutFolders = shortcutFolders ?? ShortcutFolder.Default;
        _isRunning = isRunning ?? (name => Process.GetProcessesByName(name).Length > 0);
    }

    private string StatePath => Path.Combine(_dataDirectory, "state.json");

    public static string DefaultDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hadar");

    /// <summary>A fix with no detection paths is always offered.</summary>
    public bool IsInstalled(Fix fix) =>
        fix.Detect.Length == 0 || fix.Detect.SelectMany(Find).Any();

    /// <summary>The program is offered when one of its paths exists.</summary>
    public bool IsInstalled(AppInfo app) =>
        app.Detect.Length == 0 || app.Detect.SelectMany(Find).Any();

    /// <summary>The program's own executable, used only to read its icon. Null when not found.</summary>
    public string? FindExecutable(AppInfo app) =>
        app.Detect.SelectMany(Find).FirstOrDefault(path => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path));

    /// <summary>
    /// For a program installed in an unusual folder: the program its shortcuts open. Slow, so it is a separate step.
    /// Only for the detect entries that are a plain file name.
    /// </summary>
    public string? FindByShortcut(AppInfo app) =>
        app.Detect.Where(IsFileName).SelectMany(name => Shortcuts(name)).Select(s => s.File.TargetPath).FirstOrDefault(File.Exists);

    private static bool IsFileName(string entry) => entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && entry.IndexOfAny(['\\', '/', ':', '%']) < 0;

    /// <summary>The path that the program's installer registered in Windows (App Paths).</summary>
    private static IEnumerable<string> Registered(string name)
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name);
            if (key?.GetValue(null) is string path && File.Exists(path = path.Trim('"'))) yield return path;
        }
    }

    /// <summary>The existing files or folders for a path, or the registered program for a plain file name. One folder in it may hold a * (a version in its name); the newest name comes first.</summary>
    private IEnumerable<string> Find(string path)
    {
        if (IsFileName(path)) return Registered(path);
        var full = _expand(path);
        var star = full.IndexOf('*');
        if (star < 0) return File.Exists(full) || Directory.Exists(full) ? [full] : [];
        var start = full.LastIndexOf('\\', star);
        var end = full.IndexOf('\\', star);
        if (start < 0 || end < 0 || !Directory.Exists(full[..start])) return [];
        return Directory.GetDirectories(full[..start], full[(start + 1)..end])
            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(d => d + full[end..])
            .Where(p => File.Exists(p) || Directory.Exists(p));
    }

    public IReadOnlyList<string> RunningApps(Fix fix) => fix.CloseApps.Where(_isRunning).ToList();

    public FixState GetState(Fix fix)
    {
        foreach (var action in fix.Actions)
        {
            if (action.Type == Fix.ShortcutType)
            {
                var shortcuts = Shortcuts(action.Target).ToList();
                if (shortcuts.Count == 0 || shortcuts.Any(s => !s.File.Has(action.Argument))) return FixState.Off;
                continue;
            }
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
        SetShortcuts(fix, on: true, sharedOnly: false);
        var entries = new List<BackupEntry>();
        foreach (var action in fix.Actions.Where(a => a.Type == Fix.ConfigType))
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
        SetShortcuts(fix, on: false, sharedOnly: false);
        if (fix.Actions.All(a => a.Type != Fix.ConfigType)) return;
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
            foreach (var action in fix.Actions.Where(a => a.Type == Fix.ConfigType && a.Default.Length > 0))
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

    /// <summary>True when shortcuts of all users have to change, which Windows allows only to an administrator.</summary>
    public bool NeedsAdministrator(Fix fix, bool on) =>
        fix.Actions.Where(a => a.Type == Fix.ShortcutType).Any(a => Shortcuts(a.Target).Any(s => s.Shared && s.File.Has(a.Argument) != on));

    /// <summary>
    /// Changes the shortcuts of the fix. The administrator copy handles only the shared ones: it may run as another user.
    /// Nothing is backed up, because removing the switch gives back the very same file.
    /// </summary>
    public void SetShortcuts(Fix fix, bool on, bool sharedOnly)
    {
        foreach (var action in fix.Actions.Where(a => a.Type == Fix.ShortcutType))
        {
            var shortcuts = Shortcuts(action.Target).Where(s => s.Shared || !sharedOnly).ToList();
            if (on && shortcuts.Count == 0) throw new NoShortcutException();
            foreach (var shortcut in shortcuts.Where(s => s.File.Has(action.Argument) != on))
                WriteAtomic(shortcut.Path, on ? shortcut.File.With(action.Argument) : shortcut.File.Without(action.Argument));
        }
    }

    private IEnumerable<(string Path, bool Shared, ShortcutFile File)> Shortcuts(string target)
    {
        foreach (var folder in _shortcutFolders)
        {
            var root = _expand(folder.Path);
            if (root.Length == 0 || !Directory.Exists(root)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = folder.Recursive, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var info in new DirectoryInfo(root).EnumerateFiles("*.lnk", options))
            {
                var path = info.FullName;
                ShortcutFile? file;
                try
                {
                    if (_knownShortcuts.TryGetValue(path, out var known) && known.Written == info.LastWriteTimeUtc && known.Length == info.Length) file = known.File;
                    else
                    {
                        file = ShortcutFile.Parse(File.ReadAllBytes(path));
                        _knownShortcuts[path] = (info.LastWriteTimeUtc, info.Length, file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (file is not null && file.TargetName.Equals(target, StringComparison.OrdinalIgnoreCase)) yield return (path, folder.Shared, file);
            }
        }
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

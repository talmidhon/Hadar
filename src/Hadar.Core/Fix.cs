namespace Hadar.Core;

/// <summary>
/// A declarative fix: data only, never code. A fix can only describe the limited
/// actions the engine knows how to perform, so a fix written by anyone is safe to show and apply.
/// The properties use set and not init: the generated JSON reader puts null in an init property that the file leaves out.
/// </summary>
public sealed class Fix
{
    public string Id { get; set; } = "";
    /// <summary>Display name of the program the fix belongs to (groups fixes in the window).</summary>
    public string App { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>A known or reported side effect, always shown under the description.</summary>
    public string Warning { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>Still being tested: offered only to those who joined the trial versions, or where it is already on.</summary>
    public bool Testers { get; set; }
    /// <summary>Paths (environment variables allowed). The fix is offered only if one of them exists.</summary>
    public string[] Detect { get; set; } = [];
    /// <summary>Process names (without .exe) that must be closed while the fix is applied or undone.</summary>
    public string[] CloseApps { get; set; } = [];
    public FixAction[] Actions { get; set; } = [];

    public const string ConfigType = "config";
    public const string ShortcutType = "shortcut";

    /// <summary>True when every action is of a kind this version knows how to run.</summary>
    public bool IsSupported =>
        Id.Length > 0 && Title.Length > 0 && Actions.Length > 0 &&
        Actions.All(a => a.Type switch
        {
            ConfigType => a.File.Length > 0 && a.Key.Length > 0,
            ShortcutType => a.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsSwitch(a.Argument),
            _ => false
        });

    /// <summary>Only a plain switch such as -NoSplash, so a fix can never pass a command or a path.</summary>
    private static bool IsSwitch(string text) => text.Length > 1 && text[0] == '-' && text.Skip(1).All(char.IsAsciiLetterOrDigit);
}

/// <summary>
/// "config" sets <c>key=value</c> in a text settings file made of <c>[section]</c> blocks (like VLC's vlcrc).
/// "shortcut" adds a switch to the program's shortcuts.
/// </summary>
public sealed class FixAction
{
    public string Type { get; set; } = Fix.ConfigType;
    public string File { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    /// <summary>The program's own default. Used to undo a fix that was applied outside this app.</summary>
    public string Default { get; set; } = "";
    /// <summary>For a shortcut: the file name of the program it opens.</summary>
    public string Target { get; set; } = "";
    /// <summary>For a shortcut: the switch to add.</summary>
    public string Argument { get; set; } = "";
}

/// <summary>A program that has fixes: one block on the home screen. Lives in fixes/&lt;id&gt;/app.json.</summary>
public sealed class AppInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Paths (environment variables allowed), or a plain file name to find by its registration in Windows and by its shortcuts. The first existing .exe also provides the icon, read from the user's own computer.</summary>
    public string[] Detect { get; set; } = [];
}

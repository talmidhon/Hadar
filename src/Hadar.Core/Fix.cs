namespace Hadar.Core;

/// <summary>
/// A declarative fix: data only, never code. A fix can only describe the limited
/// actions the engine knows how to perform, so a fix written by anyone is safe to show and apply.
/// </summary>
public sealed class Fix
{
    public string Id { get; init; } = "";
    /// <summary>Display name of the program the fix belongs to (groups fixes in the window).</summary>
    public string App { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Author { get; init; } = "";
    /// <summary>Paths (environment variables allowed). The fix is offered only if one of them exists.</summary>
    public string[] Detect { get; init; } = [];
    /// <summary>Process names (without .exe) that must be closed while the fix is applied or undone.</summary>
    public string[] CloseApps { get; init; } = [];
    public FixAction[] Actions { get; init; } = [];

    public const string ConfigType = "config";

    /// <summary>True when every action is of a kind this version knows how to run.</summary>
    public bool IsSupported =>
        Id.Length > 0 && Title.Length > 0 && Actions.Length > 0 &&
        Actions.All(a => a.Type == ConfigType && a.File.Length > 0 && a.Key.Length > 0);
}

/// <summary>Sets <c>key=value</c> in a text settings file made of <c>[section]</c> blocks (like VLC's vlcrc).</summary>
public sealed class FixAction
{
    public string Type { get; init; } = Fix.ConfigType;
    public string File { get; init; } = "";
    public string Section { get; init; } = "";
    public string Key { get; init; } = "";
    public string Value { get; init; } = "";
    /// <summary>The program's own default. Used to undo a fix that was applied outside this app.</summary>
    public string Default { get; init; } = "";
}

/// <summary>A program that has fixes: one block on the home screen. Lives in fixes/&lt;id&gt;/app.json.</summary>
public sealed class AppInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Paths (environment variables allowed). The first existing .exe also provides the icon, read from the user's own computer.</summary>
    public string[] Detect { get; init; } = [];
}

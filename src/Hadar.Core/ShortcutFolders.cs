namespace Hadar.Core;

/// <summary>A place where Windows keeps shortcuts. Shared places belong to all users, so changing them needs an administrator.</summary>
public sealed record ShortcutFolder(string Path, bool Shared, bool Recursive)
{
    public static IReadOnlyList<ShortcutFolder> Default { get; } =
    [
        new(@"%ProgramData%\Microsoft\Windows\Start Menu\Programs", Shared: true, Recursive: true),
        new(@"%PUBLIC%\Desktop", Shared: true, Recursive: false),
        new(@"%APPDATA%\Microsoft\Windows\Start Menu\Programs", Shared: false, Recursive: true),
        new(@"%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar", Shared: false, Recursive: false),
        // Asked from Windows, because the desktop is often moved to OneDrive.
        new(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Shared: false, Recursive: false)
    ];
}

/// <summary>Thrown when the program has no shortcut that can be changed.</summary>
public sealed class NoShortcutException() : Exception("No shortcut was found");

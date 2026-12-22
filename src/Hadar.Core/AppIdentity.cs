using System.Text.Json;

namespace Hadar.Core;

public static class AppIdentity
{
    public static readonly KitApp App = KitIdentity.For(Versions.Normalize(typeof(AppIdentity).Assembly.GetName().Version ?? new(0, 0)));
    public static string DisplayVersion => App.Version.ToString(App.Version.Revision > 0 ? 4 : 3);
}

/// <summary>AutoTried: the version already tried without asking. Each version is tried once.</summary>
public sealed record AppSettings(bool AutoUpdate = false, bool Beta = false, DateTimeOffset? DebugUntil = null, string? AutoTried = null)
{
    /// <summary>Beside the portable program, so the choices travel with it. A development run keeps them in the user's folder.</summary>
    public static string Folder(string? root) => root is null ? FixEngine.DefaultDataDirectory : Path.Combine(root, "Data");

    private static string FilePath(string folder) => Path.Combine(folder, "settings.json");

    public static AppSettings Load(string folder)
    {
        try { return JsonSerializer.Deserialize(File.ReadAllText(FilePath(folder)), HadarJson.Default.AppSettings) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = FilePath(folder);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, HadarJson.Default.AppSettings));
        File.Move(path + ".tmp", path, true);
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hadar.Core;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    WriteIndented = true)]
[JsonSerializable(typeof(Fix))]
[JsonSerializable(typeof(AppInfo))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, List<BackupEntry>>))]
internal sealed partial class HadarJson : JsonSerializerContext;

/// <summary>The list of fixes. For now they ship inside the app; a downloaded catalog can be added next to it.</summary>
public static class FixCatalog
{
    public static Fix? Parse(string json)
    {
        try { return JsonSerializer.Deserialize(json, HadarJson.Default.Fix); }
        catch (JsonException) { return null; }
    }

    /// <summary>All embedded fixes that this version can run, ordered by app and title.</summary>
    public static IReadOnlyList<Fix> LoadEmbedded()
    {
        var assembly = typeof(FixCatalog).Assembly;
        var fixes = new List<Fix>();
        foreach (var name in ResourceNames(assembly).Where(n => !n.Name.EndsWith("/app.json")).Select(n => n.Raw))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var fix = Parse(reader.ReadToEnd());
            if (fix is { IsSupported: true }) fixes.Add(fix);
        }
        return fixes;
    }

    /// <summary>All embedded programs, ordered by name.</summary>
    public static IReadOnlyList<AppInfo> LoadApps()
    {
        var assembly = typeof(FixCatalog).Assembly;
        var apps = new List<AppInfo>();
        foreach (var name in ResourceNames(assembly).Where(n => n.Name.EndsWith("/app.json")).Select(n => n.Raw))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            try
            {
                var app = JsonSerializer.Deserialize(reader.ReadToEnd(), HadarJson.Default.AppInfo);
                if (app is { Id.Length: > 0, Name.Length: > 0 }) apps.Add(app);
            }
            catch (JsonException) { /* A broken file hides only its own program. */ }
        }
        return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Embedded names use the build machine's separator, so compare them with "/".</summary>
    private static IEnumerable<(string Raw, string Name)> ResourceNames(System.Reflection.Assembly assembly) =>
        assembly.GetManifestResourceNames()
            .Select(raw => (Raw: raw, Name: raw.Replace('\\', '/')))
            .Where(n => n.Name.StartsWith("fixes/") && n.Name.EndsWith(".json"))
            .OrderBy(n => n.Name, StringComparer.Ordinal);
}

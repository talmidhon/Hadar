using Hadar.Core;

namespace Hadar.Tests;

public class CatalogTests
{
    [Fact]
    public void Embedded_fixes_load_and_are_valid()
    {
        var fixes = FixCatalog.LoadEmbedded();
        Assert.NotEmpty(fixes);
        Assert.Equal(fixes.Count, fixes.Select(f => f.Id).Distinct().Count());
        foreach (var fix in fixes)
        {
            Assert.True(fix.IsSupported, fix.Id);
            Assert.NotEmpty(fix.App);
            Assert.NotEmpty(fix.Description);
            Assert.NotNull(fix.Warning);
            Assert.NotNull(fix.CloseApps);
            Assert.All(fix.Actions.Where(a => a.Type == Fix.ConfigType), a => { Assert.NotEmpty(a.Value); Assert.NotEmpty(a.Default); });
        }
    }

    [Fact]
    public void Fix_files_match_the_files_on_disk()
    {
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "fixes"));
        Assert.True(Directory.Exists(dir), dir);
        var files = Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories);
        Assert.Equal(files.Count(f => Path.GetFileName(f) != "app.json"), FixCatalog.LoadEmbedded().Count);
        Assert.Equal(files.Count(f => Path.GetFileName(f) == "app.json"), FixCatalog.LoadApps().Count);
    }

    [Fact]
    public void Every_fix_belongs_to_a_known_app()
    {
        var apps = FixCatalog.LoadApps();
        Assert.NotEmpty(apps);
        Assert.Equal(apps.Count, apps.Select(a => a.Id).Distinct().Count());
        Assert.All(FixCatalog.LoadEmbedded(), f => Assert.Contains(apps, a => a.Id == f.App));
    }

    [Fact]
    public void Detect_paths_are_read_from_json()
    {
        Assert.All(FixCatalog.LoadApps(), a => Assert.NotEmpty(a.Detect));
        Assert.All(FixCatalog.LoadEmbedded(), f => Assert.NotEmpty(f.Detect));
    }

    [Fact]
    public void Unknown_action_type_is_not_supported()
    {
        var fix = FixCatalog.Parse("""{ "id": "x", "title": "t", "actions": [ { "type": "run-script", "file": "a", "key": "b" } ] }""");
        Assert.NotNull(fix);
        Assert.False(fix!.IsSupported);
    }

    [Fact]
    public void Only_the_Photoshop_fix_is_for_testers() =>
        Assert.Equal(["photoshop.no-splash"], FixCatalog.LoadEmbedded().Where(f => f.Testers).Select(f => f.Id));

    [Fact]
    public void Broken_json_is_ignored()
    {
        Assert.Null(FixCatalog.Parse("{ not json"));
    }
}

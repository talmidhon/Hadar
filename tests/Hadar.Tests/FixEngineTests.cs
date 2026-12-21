using System.Text;
using Hadar.Core;

namespace Hadar.Tests;

public sealed class FixEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hadar-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _config;
    private bool _running;

    private const string Original = "[qt] # Qt interface\n\n#qt-icon-change=1\n\n#qt-recentplay=1\n\n[core]\n";

    public FixEngineTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "app"));
        _config = Path.Combine(_root, "app", "vlcrc");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FixEngine Engine() =>
        new(Path.Combine(_root, "data"), path => path.Replace("%ROOT%", _root), name => _running && name == "vlc");

    private static Fix IconFix() => new()
    {
        Id = "vlc.icon-season",
        App = "VLC",
        Title = "t",
        Detect = ["%ROOT%\\app"],
        CloseApps = ["vlc"],
        Actions = [new FixAction { File = "%ROOT%\\app\\vlcrc", Section = "qt", Key = "qt-icon-change", Value = "0", Default = "1" }]
    };

    [Fact]
    public void Apply_then_undo_restores_the_file_exactly()
    {
        File.WriteAllText(_config, Original, new UTF8Encoding(true));
        var before = File.ReadAllBytes(_config);
        var engine = Engine();
        var fix = IconFix();

        Assert.Equal(FixState.Off, engine.GetState(fix));
        engine.Apply(fix);
        Assert.Equal(FixState.On, engine.GetState(fix));
        Assert.Contains("\nqt-icon-change=0\n", File.ReadAllText(_config));

        engine.Undo(fix);
        Assert.Equal(FixState.Off, engine.GetState(fix));
        Assert.Equal(before, File.ReadAllBytes(_config));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "app"), "*.hadar-tmp"));
    }

    [Fact]
    public void Apply_keeps_a_copy_of_the_original_file()
    {
        File.WriteAllText(_config, Original);
        Engine().Apply(IconFix());
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(_root, "data", "backups")));
        Assert.Equal(Original, File.ReadAllText(backup));
    }

    [Fact]
    public void Apply_creates_the_file_when_the_program_never_wrote_one()
    {
        var engine = Engine();
        var fix = IconFix();
        engine.Apply(fix);
        Assert.Equal(FixState.On, engine.GetState(fix));
        engine.Undo(fix);
        Assert.Equal(FixState.Off, engine.GetState(fix));
    }

    [Fact]
    public void Applying_twice_keeps_the_first_undo_record()
    {
        File.WriteAllText(_config, Original);
        var engine = Engine();
        var fix = IconFix();
        engine.Apply(fix);
        engine.Apply(fix);
        engine.Undo(fix);
        Assert.Equal(Original, File.ReadAllText(_config));
    }

    [Fact]
    public void Undo_of_a_fix_applied_elsewhere_returns_to_the_default()
    {
        File.WriteAllText(_config, "[qt]\nqt-icon-change=0\n");
        var engine = Engine();
        var fix = IconFix();
        Assert.Equal(FixState.On, engine.GetState(fix));
        engine.Undo(fix);
        Assert.Equal("[qt]\n#qt-icon-change=1\n", File.ReadAllText(_config));
    }

    [Fact]
    public void Running_program_blocks_apply_and_undo_without_touching_the_file()
    {
        File.WriteAllText(_config, Original);
        var engine = Engine();
        _running = true;
        var error = Assert.Throws<AppRunningException>(() => engine.Apply(IconFix()));
        Assert.Equal(["vlc"], error.Apps);
        Assert.Throws<AppRunningException>(() => engine.Undo(IconFix()));
        Assert.Equal(Original, File.ReadAllText(_config));
    }

    [Fact]
    public void IsInstalled_follows_the_detect_paths()
    {
        var engine = Engine();
        Assert.True(engine.IsInstalled(IconFix()));
        Assert.False(engine.IsInstalled(new Fix { Detect = ["%ROOT%\\missing"] }));
        Assert.True(engine.IsInstalled(new Fix()));
    }

    [Fact]
    public void App_is_detected_and_its_executable_found_only_when_present()
    {
        var engine = Engine();
        var exe = Path.Combine(_root, "app", "vlc.exe");
        var app = new AppInfo { Id = "vlc", Name = "VLC", Detect = ["%ROOT%\\app\\vlc.exe", "%ROOT%\\app"] };
        Assert.True(engine.IsInstalled(app));
        Assert.Null(engine.FindExecutable(app));
        File.WriteAllText(exe, "");
        Assert.Equal(exe, engine.FindExecutable(app));
        Assert.False(engine.IsInstalled(new AppInfo { Detect = ["%ROOT%\\missing"] }));
    }
}

using System.Buffers.Binary;
using System.Text;
using Hadar.Core;

namespace Hadar.Tests;

public sealed class ShortcutTests : IDisposable
{
    private const string Switch = "-NoSplash";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hadar-tests-" + Guid.NewGuid().ToString("N"));

    public ShortcutTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "shared", "Adobe"));
        Directory.CreateDirectory(Path.Combine(_root, "user"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FixEngine Engine() => new(Path.Combine(_root, "data"), p => p.Replace("%ROOT%", _root), _ => false,
        [new(@"%ROOT%\shared", Shared: true, Recursive: true), new(@"%ROOT%\user", Shared: false, Recursive: false), new(@"%ROOT%\missing", false, false)]);

    private static Fix SplashFix() => FixCatalog.LoadEmbedded().Single(f => f.Id == "photoshop.no-splash");

    /// <summary>A shortcut built by the published format, with an id list before the strings and extra data after them.</summary>
    private static byte[] Link(string target, string? arguments = null, bool unicode = true, bool linkInfo = true)
    {
        var bytes = new List<byte>(new byte[0x4C]);
        void U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); bytes.AddRange(b); }
        void U32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); bytes.AddRange(b); }
        void Text(string s) { U16(s.Length); bytes.AddRange((unicode ? Encoding.Unicode : Encoding.Latin1).GetBytes(s)); }
        U16(6); bytes.AddRange([4, 0, 9, 9, 0, 0]);
        if (linkInfo)
        {
            var path = Encoding.Latin1.GetBytes(target + "\0");
            U32(0x1C + path.Length + 1); U32(0x1C); U32(1); U32(0); U32(0x1C); U32(0); U32(0x1C + path.Length);
            bytes.AddRange(path); bytes.Add(0);
        }
        Text("name"); Text(@"..\" + Path.GetFileName(target)); Text(@"C:\work");
        if (arguments is not null) Text(arguments);
        Text("icon.ico");
        bytes.AddRange([1, 2, 3, 4, 0, 0, 0, 0]);
        var result = bytes.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result, 0x4C);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0x14), 0x1 | (linkInfo ? 0x2 : 0) | 0x4 | 0x8 | 0x10 | (arguments is null ? 0 : 0x20) | 0x40 | (unicode ? 0x80 : 0));
        return result;
    }

    private const string Photoshop = @"C:\Program Files\Adobe\Adobe Photoshop 2025\Photoshop.exe";

    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, true)]
    [InlineData("\"C:\\my file.psd\" -x", true, true)]
    [InlineData("a  b", true, false)]
    public void Adding_then_removing_gives_back_the_same_bytes(string? arguments, bool unicode, bool linkInfo)
    {
        var original = Link(Photoshop, arguments, unicode, linkInfo);
        var link = ShortcutFile.Parse(original)!;
        Assert.Equal("Photoshop.exe", link.TargetName);
        Assert.False(link.Has(Switch));
        var changed = ShortcutFile.Parse(link.With(Switch))!;
        Assert.Equal(arguments is null ? Switch : arguments + " " + Switch, changed.Arguments);
        Assert.Equal("Photoshop.exe", changed.TargetName);
        Assert.Equal(original, changed.Without(Switch));
    }

    [Fact]
    public void Broken_files_are_not_read_as_shortcuts()
    {
        Assert.Null(ShortcutFile.Parse([]));
        Assert.Null(ShortcutFile.Parse(new byte[200]));
        var link = Link(Photoshop, "-a");
        for (var length = 0; length < 0x4C + 60; length++) Assert.Null(ShortcutFile.Parse(link[..length]));
    }

    [Fact]
    public void Fix_changes_every_shortcut_of_the_program_and_no_other()
    {
        string shared = Path.Combine(_root, "shared", "Adobe", "ps.lnk"), user = Path.Combine(_root, "user", "ps.lnk"), other = Path.Combine(_root, "user", "other.lnk");
        File.WriteAllBytes(shared, Link(Photoshop));
        File.WriteAllBytes(user, Link(Photoshop, "-a"));
        File.WriteAllBytes(other, Link(@"C:\x\NotPhotoshop.exe"));
        var before = new[] { shared, user, other }.Select(File.ReadAllBytes).ToList();
        var engine = Engine();
        var fix = SplashFix();

        Assert.Equal(FixState.Off, engine.GetState(fix));
        Assert.True(engine.NeedsAdministrator(fix, on: true));
        engine.SetShortcuts(fix, on: true, sharedOnly: true);
        Assert.Equal(before[1], File.ReadAllBytes(user));
        Assert.False(engine.NeedsAdministrator(fix, on: true));
        Assert.Equal(FixState.Off, engine.GetState(fix));

        engine.Apply(fix);
        Assert.Equal(FixState.On, engine.GetState(fix));
        Assert.Equal(before[2], File.ReadAllBytes(other));
        Assert.True(engine.NeedsAdministrator(fix, on: false));

        engine.Undo(fix);
        Assert.Equal(FixState.Off, engine.GetState(fix));
        Assert.Equal(before, new[] { shared, user, other }.Select(File.ReadAllBytes));
    }

    [Fact]
    public void Program_in_an_unusual_folder_is_found_by_its_shortcut()
    {
        var exe = Path.Combine(_root, "Other place", "Photoshop.exe");
        var app = new AppInfo { Detect = [@"%ROOT%\Adobe Photoshop*\Photoshop.exe", "Photoshop.exe"] };
        File.WriteAllBytes(Path.Combine(_root, "user", "ps.lnk"), Link(exe));
        Assert.Null(Engine().FindByShortcut(app)); // A shortcut left after the program was removed.
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "");
        Assert.Equal(exe, Engine().FindByShortcut(app));
        Assert.Null(Engine().FindByShortcut(new AppInfo { Detect = [@"%ROOT%\x\Photoshop.exe"] }));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void Shortcut_written_by_Windows_gives_its_full_path_and_keeps_its_bytes()
    {
        // A real shortcut: Windows itself chooses how to save the path.
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Another drive")).FullName;
        string exe = Path.Combine(folder, "Photoshop.exe"), path = Path.Combine(_root, "user", "real.lnk");
        File.WriteAllText(exe, "");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var shortcut = shell.CreateShortcut(path);
        shortcut.TargetPath = exe;
        shortcut.Save();

        var original = File.ReadAllBytes(path);
        var link = ShortcutFile.Parse(original)!;
        Assert.Equal("Photoshop.exe", link.TargetName);
        // Windows may write a short folder name in full, so only the end of the path is compared.
        Assert.EndsWith(@"\Another drive\Photoshop.exe", link.TargetPath);
        Assert.Equal(link.TargetPath, Engine().FindByShortcut(new AppInfo { Detect = ["Photoshop.exe"] }));
        Assert.Equal(original, ShortcutFile.Parse(link.With(Switch))!.Without(Switch));
    }

    [Fact]
    public void Without_a_shortcut_the_fix_says_so()
    {
        Assert.Throws<NoShortcutException>(() => Engine().Apply(SplashFix()));
        Assert.Equal(FixState.Off, Engine().GetState(SplashFix()));
    }

    [Theory]
    [InlineData("-NoSplash", true)]
    [InlineData("NoSplash", false)]
    [InlineData("-a \"C:\\x.jsx\"", false)]
    [InlineData("", false)]
    public void Only_a_plain_switch_is_supported(string argument, bool supported) =>
        Assert.Equal(supported, new Fix { Id = "x", Title = "t", Actions = [new FixAction { Type = "shortcut", Target = "a.exe", Argument = argument }] }.IsSupported);

    [Fact]
    public void Version_in_the_folder_name_is_found_newest_first()
    {
        foreach (var year in new[] { "2022", "2025" })
        {
            Directory.CreateDirectory(Path.Combine(_root, "Adobe Photoshop " + year));
            File.WriteAllText(Path.Combine(_root, "Adobe Photoshop " + year, "Photoshop.exe"), "");
        }
        var app = new AppInfo { Detect = [@"%ROOT%\Adobe Photoshop*\Photoshop.exe"] };
        Assert.True(Engine().IsInstalled(app));
        Assert.EndsWith(@"2025\Photoshop.exe", Engine().FindExecutable(app));
        Assert.False(Engine().IsInstalled(new AppInfo { Detect = [@"%ROOT%\Other*\Photoshop.exe"] }));
    }
}

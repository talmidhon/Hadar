using System.Text;
using Hadar.Core;

namespace Hadar.Tests;

public class ConfigTextTests
{
    private static ConfigText Load(string text, bool bom = false) =>
        ConfigText.Parse((bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []).Concat(Encoding.UTF8.GetBytes(text)).ToArray());

    private static string Save(ConfigText text) => Encoding.UTF8.GetString(text.ToBytes());

    private const string Sample =
        "[qt] # Qt interface\n\n# Allow automatic icon changes (בוליאני)\n#qt-icon-change=1\n\n# Other\n#qt-recentplay=1\n\n[core] # core program\n\n#metadata-network-access=0\n";

    [Fact]
    public void Set_uncomments_the_default_line_in_place()
    {
        var text = Load(Sample);
        var result = text.Set("qt", "qt-icon-change", "0");
        Assert.True(result.Changed);
        Assert.Equal("#qt-icon-change=1", result.PreviousLine);
        Assert.Equal(Sample.Replace("#qt-icon-change=1", "qt-icon-change=0"), Save(text));
    }

    [Fact]
    public void Set_with_the_same_value_changes_nothing()
    {
        var text = Load("[qt]\nqt-icon-change=0\n");
        Assert.False(text.Set("qt", "qt-icon-change", "0").Changed);
        Assert.Equal("[qt]\nqt-icon-change=0\n", Save(text));
    }

    [Fact]
    public void Set_replaces_an_active_line_with_another_value()
    {
        var text = Load("[qt]\nqt-icon-change=1\n");
        var result = text.Set("qt", "qt-icon-change", "0");
        Assert.Equal("qt-icon-change=1", result.PreviousLine);
        Assert.Equal("0", text.GetValue("qt", "qt-icon-change"));
    }

    [Fact]
    public void Key_prefix_of_another_key_is_not_matched()
    {
        var text = Load("[qt]\n#qt-recentplay-filter=\n#qt-recentplay=1\n");
        text.Set("qt", "qt-recentplay", "0");
        Assert.Equal("[qt]\n#qt-recentplay-filter=\nqt-recentplay=0\n", Save(text));
    }

    [Fact]
    public void Missing_key_is_added_at_the_end_of_its_section()
    {
        var text = Load("[qt] # Qt\n#a=1\n\n[core]\n#b=1\n");
        var result = text.Set("qt", "qt-icon-change", "0");
        Assert.Null(result.PreviousLine);
        Assert.Equal("[qt] # Qt\n#a=1\nqt-icon-change=0\n\n[core]\n#b=1\n", Save(text));
    }

    [Fact]
    public void Missing_section_is_appended_and_empty_file_works()
    {
        var text = Load("");
        text.Set("qt", "qt-icon-change", "0");
        Assert.Equal("[qt]\nqt-icon-change=0\n", Save(text));

        var other = Load("[core]\n#b=1\n");
        other.Set("qt", "x", "1");
        Assert.Equal("[core]\n#b=1\n\n[qt]\nx=1\n", Save(other));
    }

    [Fact]
    public void Same_key_in_another_section_is_left_alone()
    {
        var text = Load("[other]\nqt-icon-change=1\n[qt]\n#qt-icon-change=1\n");
        text.Set("qt", "qt-icon-change", "0");
        Assert.Equal("[other]\nqt-icon-change=1\n[qt]\nqt-icon-change=0\n", Save(text));
    }

    [Fact]
    public void Bom_and_crlf_are_preserved()
    {
        var text = Load("[qt]\r\n#qt-icon-change=1\r\n", bom: true);
        text.Set("qt", "qt-icon-change", "0");
        var bytes = text.ToBytes();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("[qt]\r\nqt-icon-change=0\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public void Restore_puts_back_the_exact_original_line_or_removes_the_added_one()
    {
        var text = Load(Sample);
        var changed = text.Set("qt", "qt-icon-change", "0");
        Assert.True(text.Restore("qt", "qt-icon-change", changed.PreviousLine));
        Assert.Equal(Sample, Save(text));

        var added = Load("[qt]\n#a=1\n");
        var result = added.Set("qt", "new-key", "5");
        Assert.True(added.Restore("qt", "new-key", result.PreviousLine));
        Assert.Equal("[qt]\n#a=1\n", Save(added));
    }

    [Fact]
    public void CommentOut_returns_to_the_default_form()
    {
        var text = Load("[qt]\nqt-icon-change=0\n");
        Assert.True(text.CommentOut("qt", "qt-icon-change", "1"));
        Assert.Equal("[qt]\n#qt-icon-change=1\n", Save(text));
    }
}

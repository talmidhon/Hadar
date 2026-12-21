using System.Text;
using System.Text.RegularExpressions;

namespace Hadar.Core;

/// <summary>Result of <see cref="ConfigText.Set"/>.</summary>
/// <param name="Changed">False when the file already had the wanted value.</param>
/// <param name="PreviousLine">The whole original line (possibly a commented default), or null when the key did not exist.</param>
public readonly record struct SetResult(bool Changed, string? PreviousLine);

/// <summary>
/// Minimal line-based editor for <c>[section]</c> / <c>key=value</c> files, written for VLC's vlcrc:
/// defaults appear as <c>#key=value</c>, changed values are uncommented, and the file keeps its
/// BOM, line endings and every line we do not touch.
/// </summary>
public sealed class ConfigText
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly List<string> _lines;
    private readonly bool _bom;
    private readonly string _cr; // "\r" when the file uses CRLF, otherwise ""

    private ConfigText(List<string> lines, bool bom, string cr)
    {
        _lines = lines;
        _bom = bom;
        _cr = cr;
    }

    public static ConfigText Parse(byte[]? bytes)
    {
        bytes ??= [];
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var skip = bom ? 3 : 0;
        var text = Utf8.GetString(bytes, skip, bytes.Length - skip);
        var crlf = Regex.Count(text, "\r\n");
        var lf = Regex.Count(text, "(?<!\r)\n");
        var lines = text.Length == 0 ? new List<string>() : [.. text.Split('\n')];
        return new ConfigText(lines, bom, crlf > lf ? "\r" : "");
    }

    public byte[] ToBytes()
    {
        var body = Utf8.GetBytes(string.Join('\n', _lines));
        if (!_bom) return body;
        var result = new byte[body.Length + 3];
        result[0] = 0xEF; result[1] = 0xBB; result[2] = 0xBF;
        body.CopyTo(result, 3);
        return result;
    }

    /// <summary>The value currently in effect (last uncommented line wins, like VLC), or null.</summary>
    public string? GetValue(string section, string key)
    {
        var index = Find(section, key, commented: false);
        return index < 0 ? null : ValueOf(_lines[index]);
    }

    public SetResult Set(string section, string key, string value)
    {
        var index = Find(section, key, commented: false);
        if (index >= 0)
        {
            var previous = _lines[index];
            if (string.Equals(ValueOf(previous), value, StringComparison.Ordinal)) return new SetResult(false, null);
            _lines[index] = $"{key}={value}" + CrOf(previous);
            return new SetResult(true, previous);
        }

        index = Find(section, key, commented: true);
        if (index >= 0)
        {
            var previous = _lines[index];
            _lines[index] = $"{key}={value}" + CrOf(previous);
            return new SetResult(true, previous);
        }

        Insert(section, $"{key}={value}{_cr}");
        return new SetResult(true, null);
    }

    /// <summary>Puts back what <see cref="Set"/> replaced. A null <paramref name="previousLine"/> removes the added line.</summary>
    public bool Restore(string section, string key, string? previousLine)
    {
        var index = Find(section, key, commented: false);
        if (index < 0) index = Find(section, key, commented: true);
        if (index < 0) return false;
        if (previousLine is null) _lines.RemoveAt(index);
        else _lines[index] = previousLine;
        return true;
    }

    /// <summary>Turns an active line back into VLC's default form <c>#key=default</c>.</summary>
    public bool CommentOut(string section, string key, string defaultValue)
    {
        var index = Find(section, key, commented: false);
        if (index < 0) return false;
        _lines[index] = $"#{key}={defaultValue}" + CrOf(_lines[index]);
        return true;
    }

    private static string CrOf(string line) => line.EndsWith('\r') ? "\r" : "";

    private static string ValueOf(string line)
    {
        var at = line.IndexOf('=');
        return at < 0 ? "" : line[(at + 1)..].Trim();
    }

    private static string? SectionOf(string line)
    {
        var text = line.TrimStart();
        if (!text.StartsWith('[')) return null;
        var end = text.IndexOf(']');
        return end > 0 ? text[1..end].Trim() : null;
    }

    private int Find(string section, string key, bool commented)
    {
        var pattern = new Regex(commented ? $@"^\s*#\s*{Regex.Escape(key)}\s*=" : $@"^\s*{Regex.Escape(key)}\s*=");
        string? current = null;
        var found = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var header = SectionOf(_lines[i]);
            if (header is not null) { current = header; continue; }
            if (section.Length > 0 && !string.Equals(current, section, StringComparison.OrdinalIgnoreCase)) continue;
            if (pattern.IsMatch(_lines[i])) found = i;
        }
        return found;
    }

    private void Insert(string section, string line)
    {
        var header = -1;
        for (var i = 0; i < _lines.Count; i++)
            if (string.Equals(SectionOf(_lines[i]), section, StringComparison.OrdinalIgnoreCase)) { header = i; break; }

        if (header < 0 || section.Length == 0)
        {
            AppendBlock(section, line);
            return;
        }

        var end = header + 1;
        while (end < _lines.Count && SectionOf(_lines[end]) is null) end++;
        // The empty last element only marks the final line break.
        if (end == _lines.Count && _lines[^1].Length == 0) end--;
        while (end - 1 > header && _lines[end - 1].Trim().Length == 0) end--;
        _lines.Insert(end, line);
    }

    private void AppendBlock(string section, string line)
    {
        var block = new List<string>();
        if (_lines.Count > 0) block.Add(_cr);
        if (section.Length > 0) block.Add($"[{section}]{_cr}");
        block.Add(line);

        if (_lines.Count == 0) { _lines.AddRange(block); _lines.Add(""); return; }
        if (_lines[^1].Length == 0) _lines.InsertRange(_lines.Count - 1, block);
        else { _lines.AddRange(block); }
    }
}

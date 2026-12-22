using System.Buffers.Binary;
using System.Text;

namespace Hadar.Core;

/// <summary>
/// Reads a Windows shortcut (.lnk, the documented MS-SHLLINK format) and changes only its arguments.
/// Every other byte is kept, so removing an added argument gives back the original file.
/// </summary>
public sealed class ShortcutFile
{
    private const int HeaderSize = 0x4C, FlagsOffset = 0x14;
    private const uint HasIdList = 0x1, HasLinkInfo = 0x2, HasName = 0x4, HasRelativePath = 0x8, HasWorkingDir = 0x10, HasArguments = 0x20, IsUnicode = 0x80;

    /// <summary>The language of this Windows: a Hebrew folder name is often saved this way and not in Unicode.</summary>
    private static readonly Encoding SystemText = CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.Latin1;

    private readonly byte[] _bytes;
    private readonly uint _flags;
    private readonly int _argumentsStart, _argumentsEnd;

    /// <summary>File name of the program the shortcut opens, or empty when it is not a file.</summary>
    public string TargetName { get; } = "";
    /// <summary>Full path of that program, or empty when the shortcut does not hold it.</summary>
    public string TargetPath { get; } = "";
    public string Arguments { get; } = "";

    private Encoding Text => (_flags & IsUnicode) != 0 ? Encoding.Unicode : Encoding.Latin1;

    private ShortcutFile(byte[] bytes)
    {
        _bytes = bytes;
        _flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(FlagsOffset));
        var position = HeaderSize;
        if ((_flags & HasIdList) != 0) position += 2 + UInt16(position);
        if ((_flags & HasLinkInfo) != 0)
        {
            var size = Int32(position);
            TargetPath = LinkInfoPath(bytes.AsSpan(position, size));
            TargetName = NameOf(TargetPath);
            position += size;
        }
        if ((_flags & HasName) != 0) ReadString(ref position);
        if ((_flags & HasRelativePath) != 0)
        {
            var relative = NameOf(ReadString(ref position));
            if (TargetName.Length == 0) TargetName = relative;
        }
        if ((_flags & HasWorkingDir) != 0) ReadString(ref position);
        _argumentsStart = position;
        if ((_flags & HasArguments) != 0) Arguments = ReadString(ref position);
        _argumentsEnd = position;
        if (position > bytes.Length) throw new InvalidDataException();
    }

    /// <summary>Null when the file is not a shortcut that can be understood in full.</summary>
    public static ShortcutFile? Parse(byte[] bytes)
    {
        if (bytes.Length < HeaderSize || BinaryPrimitives.ReadInt32LittleEndian(bytes) != HeaderSize) return null;
        try { return new ShortcutFile(bytes); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IndexOutOfRangeException) { return null; }
    }

    public bool Has(string argument) => Arguments.Split(' ').Contains(argument, StringComparer.OrdinalIgnoreCase);

    public byte[] With(string argument) =>
        Has(argument) ? _bytes : Replace(Arguments.Length == 0 ? argument : Arguments + " " + argument);

    public byte[] Without(string argument) =>
        !Has(argument) ? _bytes : Replace(string.Join(' ', Arguments.Split(' ').Where(a => !a.Equals(argument, StringComparison.OrdinalIgnoreCase))));

    private byte[] Replace(string arguments)
    {
        if (arguments.Length > ushort.MaxValue) throw new InvalidDataException();
        byte[] block = [];
        if (arguments.Length > 0)
        {
            var text = Text.GetBytes(arguments);
            block = new byte[2 + text.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(block, (ushort)arguments.Length);
            text.CopyTo(block, 2);
        }
        byte[] result = [.. _bytes[.._argumentsStart], .. block, .. _bytes[_argumentsEnd..]];
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(FlagsOffset), arguments.Length > 0 ? _flags | HasArguments : _flags & ~HasArguments);
        return result;
    }

    private string ReadString(ref int position)
    {
        var length = UInt16(position) * ((_flags & IsUnicode) != 0 ? 2 : 1);
        var value = Text.GetString(_bytes, position + 2, length);
        position += 2 + length;
        return value;
    }

    private static string LinkInfoPath(ReadOnlySpan<byte> info)
    {
        const uint localPath = 0x1;
        if ((BinaryPrimitives.ReadUInt32LittleEndian(info[8..]) & localPath) == 0) return "";
        // The path is split in two. A longer header adds the same path in Unicode, for names in Hebrew.
        const int unicodeHeader = 0x24;
        if (BinaryPrimitives.ReadInt32LittleEndian(info[4..]) >= unicodeHeader && BinaryPrimitives.ReadInt32LittleEndian(info[28..]) > 0)
            return Wide(info, 28) + Wide(info, 32);
        return Ansi(info, 16) + Ansi(info, 24);
    }

    private static string Ansi(ReadOnlySpan<byte> info, int pointer)
    {
        var text = info[BinaryPrimitives.ReadInt32LittleEndian(info[pointer..])..];
        var end = text.IndexOf((byte)0);
        return SystemText.GetString(end < 0 ? text : text[..end]);
    }

    private static string Wide(ReadOnlySpan<byte> info, int pointer)
    {
        var offset = BinaryPrimitives.ReadInt32LittleEndian(info[pointer..]);
        if (offset == 0) return "";
        var end = offset;
        while (BinaryPrimitives.ReadUInt16LittleEndian(info[end..]) != 0) end += 2;
        return Encoding.Unicode.GetString(info[offset..end]);
    }

    private static string NameOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
    private int UInt16(int position) => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(position));
    private int Int32(int position) => BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(position));
}

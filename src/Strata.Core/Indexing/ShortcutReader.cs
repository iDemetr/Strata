using System.Buffers.Binary;
using System.Text;

namespace CORE.Indexing;

/// <summary>Reads a conservative subset of Shell Link targets from supplied bytes only.</summary>
internal static class ShortcutReader
{
    private static readonly Encoding Unicode = new UnicodeEncoding(false, false, true);

    internal static string? LocalTarget(ReadOnlySpan<byte> bytes, string shortcutPath) =>
        LocalTarget(bytes, shortcutPath, out _);

    internal static string? LocalTarget(ReadOnlySpan<byte> bytes, string shortcutPath, out ShortcutConflict? conflict)
    {
        conflict = null;
        if (bytes.Length < 80 || bytes.Length > 1024 * 1024) return null;
        try
        {
            if (U32(bytes, 0) != 0x4c ||
                !bytes.Slice(4, 16).SequenceEqual(new byte[] { 1, 0x14, 2, 0, 0, 0, 0, 0, 0xc0, 0, 0, 0, 0, 0, 0, 0x46 }))
                return null;
            uint flags = U32(bytes, 20);
            // Reject flags that can redirect the target or change LinkInfo interpretation.
            const uint supportedFlags = 0xff | 0x2000 | 0x4000 | 0x80000;
            if ((flags & ~supportedFlags) != 0) return null;
            // An ID list alone may describe a different target than RelativePath.
            if ((flags & 3) == 1) return null;
            int pos = 0x4c;
            if ((flags & 1) != 0)
            {
                int size = U16(bytes, pos);
                pos += 2;
                var ids = bytes.Slice(pos, size);
                int i = 0;
                while (true)
                {
                    int item = U16(ids, i);
                    if (item == 0) { if (i + 2 != size) return null; break; }
                    if (item < 2) return null;
                    i = checked(i + item);
                }
                pos += size;
            }
            string? target = null;
            if ((flags & 2) != 0)
            {
                int size = checked((int)U32(bytes, pos));
                var info = bytes.Slice(pos, size);
                uint header = U32(info, 4);
                if (header != 0x1c && header != 0x24) return null;
                if (size < header || U32(info, 8) != 1 || U32(info, 20) != 0) return null;
                int volume = Offset(info, 12, (int)header);
                int volumeSize = checked((int)U32(info, volume));
                if (volumeSize < 16 || volumeSize > size - volume) return null;
                var volumeInfo = info.Slice(volume, volumeSize);
                if (U32(volumeInfo, 4) > 6) return null;
                int labelOffset = checked((int)U32(volumeInfo, 12));
                bool wideLabel = labelOffset == 0x14;
                if (wideLabel) labelOffset = checked((int)U32(volumeInfo, 16));
                if (labelOffset < (wideLabel ? 20 : 16) || labelOffset >= volumeSize) return null;
                _ = ZString(volumeInfo, labelOffset, wideLabel, out _, true);
                int local = Offset(info, 16, (int)header);
                int suffix = Offset(info, 24, (int)header);
                var ranges = new List<(int Start, int End)> { (volume, volume + volumeSize) };
                string basePath = ZString(info, local, false, out int localEnd, header == 0x24);
                string tail = ZString(info, suffix, false, out int suffixEnd, header == 0x24);
                ranges.Add((local, localEnd));
                ranges.Add((suffix, suffixEnd));
                if (header == 0x24)
                {
                    int localWide = Offset(info, 28, (int)header);
                    int suffixWide = Offset(info, 32, (int)header);
                    string wideBase = ZString(info, localWide, true, out int wideBaseEnd);
                    string wideTail = ZString(info, suffixWide, true, out int wideTailEnd);
                    ranges.Add((localWide, wideBaseEnd));
                    ranges.Add((suffixWide, wideTailEnd));
                    if (!Compatible(basePath, wideBase) || !Compatible(tail, wideTail)) return null;
                    basePath = wideBase;
                    tail = wideTail;
                }
                for (int i = 0; i < ranges.Count; i++)
                    for (int j = i + 1; j < ranges.Count; j++)
                        if (ranges[i].Start < ranges[j].End && ranges[j].Start < ranges[i].End) return null;
                if (tail.StartsWith('\\') || tail.Contains(':')) return null;
                target = Canonical(tail.Length == 0 ? basePath :
                    basePath.TrimEnd('\\') + "\\" + tail, false);
                pos += size;
            }
            string? relative = null;
            for (int bit = 2; bit <= 6; bit++)
            {
                if ((flags & (1u << bit)) == 0) continue;
                int count = U16(bytes, pos);
                pos += 2;
                bool wide = (flags & 0x80) != 0;
                int length = checked(count * (wide ? 2 : 1));
                var value = bytes.Slice(pos, length);
                // Arguments are skipped without decoding or retaining them.
                if (bit == 3)
                    relative = Decode(value, wide);
                pos += length;
            }
            // Only known metadata blocks are skipped. Other blocks can redirect targets.
            while (true)
            {
                int blockSize = checked((int)U32(bytes, pos));
                if (blockSize == 0)
                {
                    if (pos != bytes.Length - 4) return null;
                    break;
                }
                if (blockSize < 8) return null;
                var block = bytes.Slice(pos, blockSize);
                uint signature = U32(block, 4);
                var accepted = signature switch
                {
                    0xa0000003 => blockSize == 0x60, // Tracker
                    0xa0000005 => blockSize == 16,   // Special folder ID, never resolved
                    0xa0000007 => blockSize == 788,  // Icon environment, never expanded
                    0xa0000009 => blockSize >= 12,   // Property store
                    0xa000000b => blockSize == 28,   // Known folder ID, never resolved
                    _ => false
                };
                if (!accepted) return null;
                pos += blockSize;
            }
            if ((flags & 2) != 0 && relative is null) return target;
            if (relative is null || relative.Length == 0 || relative[0] == '\\' ||
                relative.Contains(':')) return null;
            if (string.IsNullOrEmpty(shortcutPath)) return null;
            string? link = Canonical(shortcutPath, false, shortcut: true);
            if (link is null || !link.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
            int slash = link.LastIndexOf('\\');
            string? resolved = Canonical(link[..(slash + 1)] + relative, true);
            if ((flags & 2) != 0 && !string.Equals(target, resolved, StringComparison.OrdinalIgnoreCase))
            {
                if (target != null && resolved != null) conflict = new(target, resolved);
                return null;
            }
            return resolved;
        }
        catch (Exception e) when (e is ArgumentException or OverflowException or FormatException)
        {
            return null;
        }
    }

    private static ushort U16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(p, 2));
    private static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(p, 4));
    private static int Offset(ReadOnlySpan<byte> b, int p, int minimum)
    {
        int offset = checked((int)U32(b, p));
        if (offset < minimum || offset >= b.Length) throw new FormatException();
        return offset;
    }

    private static string ZString(ReadOnlySpan<byte> b, int start, bool wide, out int endOffset, bool fallback = false)
    {
        int step = wide ? 2 : 1;
        for (int end = start; end <= b.Length - step; end += step)
        {
            if (b[end] == 0 && (!wide || b[end + 1] == 0))
            {
                endOffset = end + step;
                var value = b.Slice(start, end - start);
                return fallback && !wide ? Encoding.Latin1.GetString(value) : Decode(value, wide);
            }
        }
        throw new FormatException();
    }

    private static string Decode(ReadOnlySpan<byte> b, bool wide)
    {
        if (wide) return Unicode.GetString(b);
        foreach (byte value in b) if (value > 0x7f) throw new FormatException();
        return Encoding.ASCII.GetString(b);
    }

    // Lexical Windows path handling only. No filesystem or device resolution.
    private static bool Compatible(string ansi, string unicode)
    {
        if (ansi.Length != unicode.Length) return false;
        for (int i = 0; i < ansi.Length; i++)
            if (ansi[i] != unicode[i] && !((ansi[i] == '?' || ansi[i] > 127) && unicode[i] > 127)) return false;
        return true;
    }

    private static string? Canonical(string path, bool allowParents, bool shortcut = false)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
            return null;
        var parts = new List<string>();
        foreach (string part in path[3..].Split('\\'))
        {
            if (part == "." && allowParents) continue;
            if (part == ".." && allowParents)
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            if (part.Length == 0 || part.EndsWith(' ') || part.EndsWith('.')) return null;
            foreach (char c in part)
                if (char.IsControl(c) || "<>:\"/|?*".Contains(c)) return null;
            string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                 stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3])))
                return null;
            parts.Add(part);
        }
        if (parts.Count == 0 || !parts[^1].EndsWith(shortcut ? ".lnk" : ".exe", StringComparison.OrdinalIgnoreCase)) return null;
        return char.ToUpperInvariant(path[0]) + @":\" + string.Join('\\', parts);
    }
}

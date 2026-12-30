using CORE.Library;
using System.ComponentModel;

namespace CORE.Indexing;

public sealed record ShortcutConflict(string LinkInfoPath, string RelativePathCandidate);

/// <summary>Optional observations of an indexed file. A shortcut target is never opened.</summary>
public sealed record IndexMetadata(ExecutableMetadata? Pe, string? ShortcutTarget, string? Issue)
{
    public ShortcutConflict? Conflict { get; init; }
    internal const int MaxShortcutBytes = 1024 * 1024;

    internal static IndexMetadata? Read(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var pe = ExecutableMetadata.Read(path);
                return pe.IsEmpty ? new(null, null, "PeEmpty") : new(pe, null, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                or Win32Exception or NotSupportedException)
            {
                return new(null, null, "PeUnavailable");
            }
        }
        if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > MaxShortcutBytes) return new(null, null, "ShortcutTooLarge");
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) return new(null, null, "ShortcutTooLarge");
            var target = ShortcutReader.LocalTarget(bytes, path, out var conflict);
            if (conflict != null && ValidConflict(conflict))
                return new(null, null, "ShortcutConflict") { Conflict = conflict };
            return IsLocalExecutable(target) ? new(null, target, null) : new(null, null, "ShortcutUnsupported");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return new(null, null, "ShortcutUnavailable");
        }
    }

    private static bool ValidConflict(ShortcutConflict conflict) =>
        IsLocalExecutable(conflict.LinkInfoPath) && IsLocalExecutable(conflict.RelativePathCandidate) &&
        !StringComparer.OrdinalIgnoreCase.Equals(conflict.LinkInfoPath, conflict.RelativePathCandidate);

    internal static bool Valid(string path, IndexMetadata? metadata)
    {
        if (metadata == null) return true;
        var extension = Path.GetExtension(path);
        if (metadata.Conflict is { } conflict)
            return extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && ValidConflict(conflict) &&
                metadata.ShortcutTarget == null && metadata.Pe == null && metadata.Issue == "ShortcutConflict";
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return metadata.ShortcutTarget == null && (metadata.Pe is { IsValid: true } && metadata.Issue == null ||
                metadata.Pe == null && metadata.Issue is "PeUnavailable" or "PeEmpty" or "ChangedDuringRead");
        if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return metadata.Pe == null && (IsLocalExecutable(metadata.ShortcutTarget) && metadata.Issue == null ||
                metadata.ShortcutTarget == null && metadata.Issue is "ShortcutUnavailable" or "ShortcutUnsupported"
                    or "ShortcutTooLarge" or "ChangedDuringRead");
        return false;
    }

    // Restrict persisted targets to canonical drive paths. This check performs no filesystem access.
    internal static bool IsLocalExecutable(string? target)
    {
        if (string.IsNullOrEmpty(target) || target.Length > 4096 || target.Length < 7 ||
            !char.IsAsciiLetter(target[0]) || target[1] != ':' || target[2] != '\\' ||
            !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        if (target[3..].Split('\\').Any(part =>
        {
            if (part.Length == 0 || part is "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => char.IsControl(c) || c is '<' or '>' or ':' or '"' or '/' or '|' or '?' or '*')) return true;
            var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                "0123456789¹²³".Contains(stem[3]);
        })) return false;
        try { return string.Equals(target, Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }
}

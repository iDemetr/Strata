using CORE.Plugins.Configuration;

namespace CORE.Indexing;

/// <summary>Conservative path hints for files. Roles do not establish ownership or authorize actions.</summary>
public static class StorageRoles
{
    /// <summary>Classify a file path without accessing the filesystem.</summary>
    public static string Classify(string path) => Evaluate(path, PluginSettings.Current.StorageRoles).Role;

    /// <summary>Return the role and the path evidence used to infer it.</summary>
    public static StorageRoleExplanation Explain(string path) => Explain(path, PluginSettings.Current.StorageRoles);

    public static StorageRoleExplanation Explain(string path, StorageRoleSettings rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var result = Evaluate(path, rules);
        return new(result.Role, result.Evidence == null ? result.Reason : result.Reason + ": " + result.Evidence);
    }

    private static (string Role, string Reason, string? Evidence) Evaluate(string? path, StorageRoleSettings rules)
    {
        if (string.IsNullOrWhiteSpace(path)) return ("Unknown", "No file path supplied.", null);
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || path.EndsWith('\\') || path.EndsWith('/'))
            return ("Unknown", "No file name supplied.", null);
        var name = segments[^1];
        var parts = name.Split('.');
        // Save evidence takes precedence even within Documents or other personal folders.
        foreach (var part in parts.Skip(1))
        {
            if (rules.SaveExtensions.Contains("." + part)) return ("Save", "Save extension", part);
        }
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            if (rules.SaveFolders.Contains(segment)) return ("Save", "Save folder", segment);
        }
        foreach (var segment in segments.Take(segments.Length - 1))
            if (rules.PersonalFolders.Contains(segment)) return ("Personal", "Personal, backup or modification folder", segment);
        foreach (var part in parts.Skip(1))
            if (rules.BackupExtensions.Contains("." + part))
                return ("Content", "Backup extension", part);
        var settings = false;
        var resources = false;
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            settings |= rules.SettingsNames.Contains(segment);
            resources |= rules.ResourceNames.Contains(segment);
        }
        settings |= rules.SettingsNames.Contains(parts[0]);
        resources |= rules.ResourceNames.Contains(parts[0]);
        // Inspect every suffix component so a protected file disguised with .tmp stays protected.
        foreach (var part in parts.Skip(1))
        {
            var suffix = "." + part;
            if (resources && (rules.ResourceExtensions.Contains(suffix) || rules.ResourceMedia.Contains(suffix)))
                return ("Resources", "Resource context and extension", part);
            if (rules.PersonalExtensions.Contains(suffix)) return ("Content", "Potential user content extension", part);
            if (rules.ExecutableExtensions.Contains(suffix)) return ("Executable", "Program extension", part);
            if (settings && rules.SettingsExtensions.Contains(suffix)) return ("Settings", "Settings context and extension", part);
        }
        // An unrecognized data file remains unknown even in a cache folder.
        if (parts.Skip(1).Any(p => rules.SettingsExtensions.Contains("." + p) || rules.ResourceExtensions.Contains("." + p)))
            return ("Unknown", "Data extension without corroborating context.", null);
        if (LogExtension(name, rules) != null) return ("Log", "Log file name.", null);
        var extension = name.LastIndexOf('.') is var dot && dot > 0 ? name[dot..] : "";
        if (rules.TempExtensions.Contains(extension))
            return ("Temporary", "Temporary extension", extension);
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            if (rules.CacheFolders.Contains(segment)) return ("Cache", "Cache folder", segment);
            if (rules.TempFolders.Contains(segment)) return ("Temporary", "Temporary folder", segment);
        }
        return ("Unknown", "No recognized file or folder evidence.", null);
    }

    // A rotated or gzip-compressed log belongs to the underlying log type.
    internal static string? LogExtension(string name, StorageRoleSettings rules)
    {
        var extensions = rules.LogExtensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var remaining = name.AsSpan();
        if (extensions.TryGetValue(Path.GetExtension(remaining), out var direct)) return direct;
        if (remaining.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            remaining = remaining[..^3];
            if (extensions.TryGetValue(Path.GetExtension(remaining), out var compressed)) return compressed;
        }
        for (var i = remaining.Length - 1; i > 0; i--)
        {
            var c = remaining[i];
            if (c == '.' && i + 1 < remaining.Length && char.IsAsciiDigit(remaining[i + 1]))
            {
                var extension = Path.GetExtension(remaining[..i]);
                if (extensions.TryGetValue(extension, out var rotated)) return rotated;
            }
            if (!char.IsAsciiDigit(c) && c is not ('.' or '_' or '-')) break;
        }
        return null;
    }

    // Protective context is independent of the selected role, including resource hints.
    internal static bool HasPersonalContext(string path, bool isDirectory) =>
        HasPersonalContext(path, isDirectory, PluginSettings.Current.StorageRoles);

    internal static bool HasPersonalContext(string path, bool isDirectory, StorageRoleSettings rules)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = isDirectory ? segments : segments.Take(Math.Max(0, segments.Length - 1));
        return folders.Any(s => rules.PersonalFolders.Contains(s) || rules.SaveFolders.Contains(s)) ||
            !isDirectory && segments.Length > 0 && segments[^1].Split('.').Skip(1)
                .Any(part => rules.PersonalExtensions.Contains("." + part) || rules.SaveExtensions.Contains("." + part));
    }

    // Keep the map's historical candidate rules independent of the descriptive role.
    internal static bool IsProtected(string path, string name) =>
        IsProtected(path, name, PluginSettings.Current.StorageRoles);

    internal static bool IsProtected(string path, string name, StorageRoleSettings rules)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => rules.SaveFolders.Contains(s) || rules.PersonalFolders.Contains(s)))
            return true;
        return name.Split('.').Skip(1).Any(part =>
        {
            var ext = "." + part;
            return rules.SaveExtensions.Contains(ext) || rules.PersonalExtensions.Contains(ext) ||
                rules.SettingsExtensions.Contains(ext) || rules.ExecutableExtensions.Contains(ext) || rules.ResourceExtensions.Contains(ext);
        });
    }

    internal static bool HasCacheOrTempFolder(string path) =>
        HasCacheOrTempFolder(path, PluginSettings.Current.StorageRoles);

    internal static bool HasCacheOrTempFolder(string path, StorageRoleSettings rules)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Take(Math.Max(0, segments.Length - 1)).Any(s => rules.CacheFolders.Contains(s) || rules.TempFolders.Contains(s));
    }
}

public sealed record StorageRoleExplanation(string Role, string Reason);

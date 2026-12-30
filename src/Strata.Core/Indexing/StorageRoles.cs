using System;
using System.Text.RegularExpressions;

namespace CORE.Indexing;

/// <summary>Conservative path hints for files. Roles do not establish ownership or authorize actions.</summary>
public static class StorageRoles
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> SaveFolders = new(Names)
        { "Saves", "Save", "SaveGames", "Save Games", "Saved Games" };
    private static readonly HashSet<string> PersonalFolders = new(Names)
    {
        "Documents", "My Documents", "Desktop", "Downloads", "Pictures", "Music", "Videos",
        "Saved", "Profiles", "UserData", "Backup", "Backups", "Mods", "Modifications", "Screenshots"
    };
    private static readonly HashSet<string> PersonalExtensions = new(Names)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".odt", ".ods", ".odp",
        ".rtf", ".txt", ".md", ".csv", ".bak", ".backup", ".mp4", ".mp3", ".wav", ".mkv",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".svg"
    };
    private static readonly HashSet<string> SaveExtensions = new(Names) { ".sav", ".save", ".savegame", ".saves" };
    private static readonly HashSet<string> SettingsExtensions = new(Names)
        { ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".config" };
    private static readonly HashSet<string> ExecutableExtensions = new(Names)
        { ".exe", ".dll", ".sys", ".msi", ".com", ".bat", ".ps1" };
    private static readonly HashSet<string> ResourceExtensions = new(Names) { ".zip", ".7z", ".db", ".sqlite", ".sqlite3" };
    private static readonly HashSet<string> SettingsNames = new(Names)
        { "settings", "config", "configuration", "preferences", "prefs", "options" };
    private static readonly HashSet<string> ResourceNames = new(Names)
        { "assets", "resources", "textures", "shaders", "locales" };
    private static readonly HashSet<string> ResourceMedia = new(Names)
        { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".svg", ".mp4", ".mp3", ".wav", ".mkv" };
    private static readonly Regex LogName = new(@"\.log(?:\.(?:[0-9][0-9._-]*)(?:\.gz)?|\.gz)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> CacheFolders = new(Names) { "Cache", "Caches" };
    private static readonly HashSet<string> TempFolders = new(Names) { "Temp", "Tmp" };

    /// <summary>Classify a file path without accessing the filesystem.</summary>
    public static string Classify(string path) => Evaluate(path).Role;

    /// <summary>Return the role and the path evidence used to infer it.</summary>
    public static StorageRoleExplanation Explain(string path)
    {
        var result = Evaluate(path);
        return new(result.Role, result.Evidence == null ? result.Reason : result.Reason + ": " + result.Evidence);
    }

    private static (string Role, string Reason, string? Evidence) Evaluate(string? path)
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
            if (SaveExtensions.Contains("." + part)) return ("Save", "Save extension", part);
        }
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            if (SaveFolders.Contains(segment)) return ("Save", "Save folder", segment);
        }
        foreach (var segment in segments.Take(segments.Length - 1))
            if (PersonalFolders.Contains(segment)) return ("Personal", "Personal, backup or modification folder", segment);
        foreach (var part in parts.Skip(1))
            if (Names.Equals(part, "bak") || Names.Equals(part, "backup"))
                return ("Content", "Backup extension", part);
        var settings = false;
        var resources = false;
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            settings |= SettingsNames.Contains(segment);
            resources |= ResourceNames.Contains(segment);
        }
        settings |= SettingsNames.Contains(parts[0]);
        resources |= ResourceNames.Contains(parts[0]);
        // Inspect every suffix component so a protected file disguised with .tmp stays protected.
        foreach (var part in parts.Skip(1))
        {
            var suffix = "." + part;
            if (resources && (ResourceExtensions.Contains(suffix) || ResourceMedia.Contains(suffix)))
                return ("Resources", "Resource context and extension", part);
            if (PersonalExtensions.Contains(suffix)) return ("Content", "Potential user content extension", part);
            if (ExecutableExtensions.Contains(suffix)) return ("Executable", "Program extension", part);
            if (settings && SettingsExtensions.Contains(suffix)) return ("Settings", "Settings context and extension", part);
        }
        // An unrecognized data file remains unknown even in a cache folder.
        if (parts.Skip(1).Any(p => SettingsExtensions.Contains("." + p) || ResourceExtensions.Contains("." + p)))
            return ("Unknown", "Data extension without corroborating context.", null);
        if (IsLog(name)) return ("Log", "Log file name.", null);
        var extension = name.LastIndexOf('.') is var dot && dot > 0 ? name[dot..] : "";
        if (Names.Equals(extension, ".tmp") || Names.Equals(extension, ".temp"))
            return ("Temporary", "Temporary extension", extension);
        foreach (var segment in segments.Take(segments.Length - 1))
        {
            if (CacheFolders.Contains(segment)) return ("Cache", "Cache folder", segment);
            if (TempFolders.Contains(segment)) return ("Temporary", "Temporary folder", segment);
        }
        return ("Unknown", "No recognized file or folder evidence.", null);
    }

    internal static bool IsLog(string name) => LogName.IsMatch(name);

    // Protective context is independent of the selected role, including resource hints.
    internal static bool HasPersonalContext(string path, bool isDirectory)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = isDirectory ? segments : segments.Take(Math.Max(0, segments.Length - 1));
        return folders.Any(s => PersonalFolders.Contains(s) || SaveFolders.Contains(s)) ||
            !isDirectory && segments.Length > 0 && segments[^1].Split('.').Skip(1)
                .Any(part => PersonalExtensions.Contains("." + part) || SaveExtensions.Contains("." + part));
    }

    // Keep the map's historical candidate rules independent of the descriptive role.
    internal static bool IsProtected(string path, string name)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => SaveFolders.Contains(s) || PersonalFolders.Contains(s)))
            return true;
        return name.Split('.').Skip(1).Any(part =>
        {
            var ext = "." + part;
            return SaveExtensions.Contains(ext) || PersonalExtensions.Contains(ext) ||
                SettingsExtensions.Contains(ext) || ExecutableExtensions.Contains(ext) || ResourceExtensions.Contains(ext);
        });
    }

    internal static bool HasCacheOrTempFolder(string path)
    {
        var segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Take(Math.Max(0, segments.Length - 1)).Any(s => CacheFolders.Contains(s) || TempFolders.Contains(s));
    }
}

public sealed record StorageRoleExplanation(string Role, string Reason);

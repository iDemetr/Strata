namespace RecognitionReport;

internal static class RootSelection
{
    internal static readonly HashSet<string> PersonalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Users", "Documents", "Desktop", "Downloads", "Pictures", "Videos", "Music",
        "AppData", "OneDrive", "Contacts", "Favorites", "Recent", "Saved Games"
    };
    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Apps", "Applications", "Programs", "Games", "Library", "Portable", "SteamLibrary", "steamapps", "common"
    };
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Archive", "Archives", "Plugins", "Extensions", "Addons", "Backup", "Backups", "Documents", "Projects"
    };
    private static readonly EnumerationOptions Local = new()
    {
        RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
    };

    internal static ReportRoot[] Select(IEnumerable<string> explicitRoots, bool standard)
    {
        var roots = new List<ReportRoot>();
        foreach (var root in explicitRoots) roots.Add(new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), "Explicit"));
        if (standard)
        {
            void Add(string? path, string origin)
            {
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                    roots.Add(new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), origin));
            }
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "StandardProgramFiles");
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "StandardProgramFilesX86");
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                foreach (var name in new[] { "Games", "GOG Games", "Epic Games", "XboxGames", "EA Games" })
                    Add(Path.Combine(drive.RootDirectory.FullName, name), "StandardGames");
                foreach (var name in new[] { "Programs", "Apps", "Applications" })
                    Add(Path.Combine(drive.RootDirectory.FullName, name), "StandardPrograms");
                Add(Path.Combine(drive.RootDirectory.FullName, "PortableApps"), "StandardPortable");
                Add(Path.Combine(drive.RootDirectory.FullName, "SteamLibrary", "steamapps", "common"), "StandardSteam");
            }
        }
        var result = roots.DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (result.Length == 0) throw new ArgumentException("Select --standard or at least one --root.");
        foreach (var root in result) Validate(root.Path);
        return result;
    }

    internal static void Validate(string path)
    {
        var full = Path.GetFullPath(path);
        if (string.Equals(Path.TrimEndingDirectorySeparator(full),
            Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full)!), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A whole volume cannot be selected. Select a program or game collection.");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            var profileParent = Directory.GetParent(profile)?.FullName;
            if (profileParent != null && IsWithin(full, profileParent))
                throw new ArgumentException("Profile trees cannot be selected. Select a non-profile program collection.");
        }
        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
        {
            if (PersonalNames.Contains(dir.Name))
                throw new ArgumentException("Personal directories cannot be selected.");
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("A selected root cannot pass through a reparse point.");
        }
    }

    internal static bool IsWithin(string path, string parent)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(parent), Path.GetFullPath(path));
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal));
    }

    // Mirror the bounded collection source conservatively. Do not let CORE browse a root
    // whose candidate paths could enter a personal directory.
    internal static bool SafeForCore(ReportRoot root, List<ReportIssue> issues)
    {
        try
        {
            return Check(new DirectoryInfo(root.Path), false, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            issues.Add(new(root.Path, ex.Message));
            return false;
        }

        bool Check(DirectoryInfo parent, bool allowGroup, int depth)
        {
            foreach (var folder in parent.EnumerateDirectories("*", Local))
            {
                if (PersonalNames.Contains(folder.Name))
                {
                    issues.Add(new(folder.FullName, "Root skipped to protect a personal directory."));
                    return false;
                }
                try
                {
                    if (new[] { "Plugins", "Extensions", "VSTPlugins", "VST2", "VST3" }
                        .Contains(folder.Name, StringComparer.OrdinalIgnoreCase) &&
                        folder.EnumerateDirectories("*", Local).Any(d => PersonalNames.Contains(d.Name)))
                    {
                        issues.Add(new(folder.FullName, "Root skipped to protect a personal directory."));
                        return false;
                    }
                    if (Excluded.Contains(folder.Name)) continue;
                    var container = Containers.Contains(folder.Name);
                    if (depth < 4 && (container || allowGroup))
                        if (!Check(folder, container, depth + 1)) return false;
                    foreach (var sub in folder.EnumerateDirectories("*", Local)
                        .Where(d => new[] { "Plugins", "Extensions", "VSTPlugins", "VST2", "VST3" }
                            .Contains(d.Name, StringComparer.OrdinalIgnoreCase)))
                        if (sub.EnumerateDirectories("*", Local).Any(d => PersonalNames.Contains(d.Name)))
                        {
                            issues.Add(new(sub.FullName, "Root skipped to protect a personal directory."));
                            return false;
                        }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    issues.Add(new(folder.FullName, ex.Message));
                }
            }            return true;
        }
    }
}
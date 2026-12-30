using CORE.Modules;

namespace CORE.Library;

// Observations contain names and locations only. A release tag records a directory
// relationship, without asserting that the directory is an installed version.
internal sealed record CandidateFile(string Path, bool LaunchLocation, string? ReleasePath = null);
internal sealed record CandidateFolder(string Path, IReadOnlyList<CandidateFile> Files,
    int Depth = 1, bool ParentHasExecutable = false, bool ParentHasAnchor = false);

internal interface ICandidateSource : IStrataModule
{
    IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues);
}

internal sealed class CollectionFolderSource() : StrataModule(ModuleRegistry.CandidateSourceModule,
    "Collection folders", ModuleKind.Source, "Enumerates selected collections and conventional executable locations."), ICandidateSource
{
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
    };
    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Apps", "Applications", "Programs", "Games", "Library", "Portable", "SteamLibrary", "steamapps", "common"
    };
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Archive", "Archives", "Plugins", "Extensions", "Addons", "Backup", "Backups", "Documents", "Projects",
        "Users", "Desktop", "Downloads", "Pictures", "Videos", "Music", "AppData", "OneDrive",
        "cache", "logs", "temp", "node_modules", ".git", "redist", "runtimes", "drivers", "services", "Updater", "Update", "Support", "Tools"
    };
    private static readonly HashSet<string> Support = new(StringComparer.OrdinalIgnoreCase)
    {
        "Updater", "Update", "Support", "Tools"
    };

    public IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues)
    {
        foreach (var root in roots)
            foreach (var candidate in Children(new DirectoryInfo(root), 1, false, false, issues))
                yield return candidate;
    }

    private static IEnumerable<CandidateFolder> Children(DirectoryInfo parent, int depth,
        bool parentExecutable, bool parentAnchor, List<DiscoveryIssue>? issues)
    {
        var children = Read(parent, () => parent.EnumerateDirectories("*", LocalOnly), issues);
        if (children is null) yield break;
        foreach (var folder in children)
        {
            if (Excluded.Contains(folder.Name) || DiscoverySignals.IsArchitecture(folder.Name) ||
                folder.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;
            var files = new List<CandidateFile>();
            if (!ReadLocations(folder, files, null, issues, out var subfolders)) continue;
            var container = Containers.Contains(folder.Name);
            var ownLaunch = files.Any(f => f.ReleasePath == null && f.LaunchLocation &&
                DiscoverySignals.IsApplicationExecutable(f.Path));
            var anchor = ownLaunch && DiscoverySignals.HasAnchor(folder.Name, files.Where(f => f.ReleasePath == null));
            // Version-shaped children are inspected only at conventional launch locations.
            // Their files remain attached to the parent rather than becoming products.
            foreach (var version in subfolders.Where(d => DiscoverySignals.IsVersion(d.Name)))
            {
                var releaseFiles = new List<CandidateFile>();
                if (!ReadLocations(version, releaseFiles, version.FullName, issues, out _)) continue;
                files.AddRange(releaseFiles);
            }
            var releaseAnchor = files.Any(f => f.ReleasePath != null && f.LaunchLocation && DiscoverySignals.IsApplicationExecutable(f.Path)) &&
                DiscoverySignals.HasAnchor(folder.Name, files.Where(f => f.ReleasePath != null));
            if (depth == 1 || files.Any(f => Path.GetExtension(f.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) ||
                DiscoverySignals.HasPackage(files))
                yield return new(folder.FullName, files.AsReadOnly(), depth, parentExecutable, parentAnchor);

            // Stop at an anchored product. Only conventional containers may extend the
            // bounded search beyond three levels. Never descend through a release.
            var descend = container || (!parentAnchor && !anchor && !releaseAnchor) || (depth == 1 && anchor);
            if (descend && (depth < 3 || depth < 5 && container))
                foreach (var nested in Children(folder, depth + 1,
                             parentExecutable || ownLaunch, parentAnchor || anchor || releaseAnchor, issues))
                    yield return nested;
        }
    }

    private static bool ReadLocations(DirectoryInfo folder, List<CandidateFile> files, string? release,
        List<DiscoveryIssue>? issues, out DirectoryInfo[] subfolders)
    {
        subfolders = [];
        if (!AddFiles(folder, true, release, files, issues)) return false;
        var subs = Read(folder, () => folder.EnumerateDirectories("*", LocalOnly), issues);
        if (subs is null) return false;
        subfolders = subs;
        foreach (var sub in subs)
        {
            if (sub.Name.Equals("bin", StringComparison.OrdinalIgnoreCase))
            {
                if (!AddFiles(sub, true, release, files, issues)) return false;
                var arches = Read(sub, () => sub.EnumerateDirectories("*", LocalOnly), issues);
                if (arches is null) return false;
                foreach (var arch in arches.Where(a => DiscoverySignals.IsArchitecture(a.Name)))
                    if (!AddFiles(arch, true, release, files, issues)) return false;
            }
            // Surface UI alternatives alongside bin without attributing child manifests to the parent.
            else if (sub.Name.Equals("ui", StringComparison.OrdinalIgnoreCase))
            {
                var targets = Read(sub, () => sub.EnumerateFiles("*.exe", LocalOnly), issues);
                if (targets is null) return false;
                foreach (var target in targets) files.Add(new(target.FullName, false, release));
            }
            else if ((Support.Contains(sub.Name) || DiscoverySignals.IsArchitecture(sub.Name)) &&
                !AddFiles(sub, false, release, files, issues))
                return false;
        }
        return true;
    }

    private static bool AddFiles(DirectoryInfo folder, bool launch, string? release, List<CandidateFile> files,
        List<DiscoveryIssue>? issues)
    {
        var found = Read(folder, () => folder.EnumerateFiles("*", LocalOnly), issues);
        if (found is null) return false;
        foreach (var file in found) files.Add(new(file.FullName, launch, release));
        return true;
    }

    private static T[]? Read<T>(DirectoryInfo folder, Func<IEnumerable<T>> read, List<DiscoveryIssue>? issues)
    {
        try { return read().ToArray(); }
        catch (Exception ex) when (issues != null && ex is IOException or UnauthorizedAccessException)
        {
            issues.Add(new(folder.FullName, ex.Message));
            return null;
        }
    }
}

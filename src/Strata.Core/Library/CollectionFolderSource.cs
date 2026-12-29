using CORE.Modules;

namespace CORE.Library;

// A source enumerates bounded, read-only observations. Recognition is a separate step.
internal sealed record CandidateFile(string Path, bool LaunchLocation);
internal sealed record CandidateFolder(string Path, IReadOnlyList<CandidateFile> Files);

internal interface ICandidateSource : IStrataModule
{
    IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues);
}

internal sealed class CollectionFolderSource() : StrataModule(ModuleRegistry.CandidateSourceModule,
    "Collection folders", ModuleKind.Source, "Enumerates selected collections and conventional executable locations."), ICandidateSource
{
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Apps", "Applications", "Programs", "Games", "Library", "Portable", "SteamLibrary", "steamapps", "common"
    };
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "Archive", "Archives", "Plugins", "Extensions", "Addons", "Backup", "Backups", "Documents", "Projects"
    };
    private static readonly HashSet<string> Support = new(StringComparer.OrdinalIgnoreCase)
    {
        "Updater", "Update", "Support", "Tools"
    };

    public IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues)
    {
        foreach (var root in roots)
        {
            var directory = new DirectoryInfo(root);
            foreach (var candidate in Children(directory, false, 0, issues))
                yield return candidate;
        }
    }

    private static IEnumerable<CandidateFolder> Children(DirectoryInfo parent, bool allowGroup, int depth,
        List<DiscoveryIssue>? issues)
    {
        var children = Read(parent, () => parent.EnumerateDirectories("*", LocalOnly), issues);
        if (children is null) yield break;
        foreach (var folder in children)
        {
            if (Excluded.Contains(folder.Name)) continue;
            var files = new List<CandidateFile>();
            if (!AddFiles(folder, true, files, issues)) continue;
            var subfolders = Read(folder, () => folder.EnumerateDirectories("*", LocalOnly), issues);
            if (subfolders is null) continue;
            var complete = true;
            foreach (var sub in subfolders)
            {
                if (string.Equals(sub.Name, "bin", StringComparison.OrdinalIgnoreCase))
                {
                    if (!AddFiles(sub, true, files, issues)) { complete = false; break; }
                    var arches = Read(sub, () => sub.EnumerateDirectories("*", LocalOnly), issues);
                    if (arches is null) { complete = false; break; }
                    foreach (var arch in arches)
                        if (new[] { "x64", "x86", "arm64" }.Contains(arch.Name, StringComparer.OrdinalIgnoreCase) &&
                            !AddFiles(arch, true, files, issues))
                            complete = false;
                }
                else if (Support.Contains(sub.Name) && !AddFiles(sub, false, files, issues))
                    complete = false;
            }
            if (!complete) continue;
            yield return new(folder.FullName, files.AsReadOnly());

            var container = Containers.Contains(folder.Name);
            var grouping = allowGroup && !files.Any(f => f.LaunchLocation &&
                string.Equals(Path.GetExtension(f.Path), ".exe", StringComparison.OrdinalIgnoreCase));
            if (depth < 4 && (container || grouping))
                foreach (var nested in Children(folder, container, depth + 1, issues))
                    yield return nested;
        }
    }

    private static bool AddFiles(DirectoryInfo folder, bool launch, List<CandidateFile> files,
        List<DiscoveryIssue>? issues)
    {
        var found = Read(folder, () => folder.EnumerateFiles("*", LocalOnly), issues);
        if (found is null) return false;
        foreach (var file in found) files.Add(new(file.FullName, launch));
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
using CORE.Modules;
using CORE.Plugins.Configuration;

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

internal sealed class CollectionFolderSource(PluginSettings settings) : StrataModule(ModuleRegistry.CandidateSourceModule,
    "Collection folders", ModuleKind.Source, "Enumerates selected collections and conventional executable locations."), ICandidateSource
{
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
    };
    public IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues) =>
        Enumerate(roots, issues, settings);

    internal static IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues,
        PluginSettings settings)
    {
        foreach (var root in roots)
            foreach (var candidate in Children(new DirectoryInfo(root), 1, false, false, issues, settings))
                yield return candidate;
    }

    private static IEnumerable<CandidateFolder> Children(DirectoryInfo parent, int depth,
        bool parentExecutable, bool parentAnchor, List<DiscoveryIssue>? issues, PluginSettings settings)
    {
        var children = Read(parent, () => parent.EnumerateDirectories("*", LocalOnly), issues);
        if (children is null) yield break;
        foreach (var folder in children)
        {
            if (settings.Folders.Excluded.Contains(folder.Name) || DiscoverySignals.IsArchitecture(folder.Name, settings) ||
                settings.Recognition.BinaryDirectories.Contains(folder.Name)) continue;
            var files = new List<CandidateFile>();
            if (!ReadLocations(folder, files, null, issues, settings, out var subfolders)) continue;
            var container = settings.Folders.Containers.Contains(folder.Name);
            var ownLaunch = files.Any(f => f.ReleasePath == null && f.LaunchLocation &&
                DiscoverySignals.IsApplicationExecutable(f.Path, settings));
            var anchor = ownLaunch && DiscoverySignals.HasAnchor(folder.Name, files.Where(f => f.ReleasePath == null), settings);
            // Version-shaped children are inspected only at conventional launch locations.
            // Their files remain attached to the parent rather than becoming products.
            foreach (var version in subfolders.Where(d => DiscoverySignals.IsVersion(d.Name, settings)))
            {
                var releaseFiles = new List<CandidateFile>();
                if (!ReadLocations(version, releaseFiles, version.FullName, issues, settings, out _)) continue;
                files.AddRange(releaseFiles);
            }
            var releaseAnchor = files.Any(f => f.ReleasePath != null && f.LaunchLocation && DiscoverySignals.IsApplicationExecutable(f.Path, settings)) &&
                DiscoverySignals.HasAnchor(folder.Name, files.Where(f => f.ReleasePath != null), settings);
            if (depth == 1 || files.Any(f => Path.GetExtension(f.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) ||
                DiscoverySignals.HasPackage(folder.FullName, files, settings))
                yield return new(folder.FullName, files.AsReadOnly(), depth, parentExecutable, parentAnchor);

            // Stop at an anchored product. Only conventional containers may extend the
            // bounded search beyond three levels. Never descend through a release.
            var descend = container || (!parentAnchor && !anchor && !releaseAnchor) || (depth == 1 && anchor);
            if (descend && (depth < 3 || depth < 5 && container))
                foreach (var nested in Children(folder, depth + 1,
                             parentExecutable || ownLaunch, parentAnchor || anchor || releaseAnchor, issues, settings))
                    yield return nested;
        }
    }

    private static bool ReadLocations(DirectoryInfo folder, List<CandidateFile> files, string? release,
        List<DiscoveryIssue>? issues, PluginSettings settings, out DirectoryInfo[] subfolders)
    {
        subfolders = [];
        if (!AddFiles(folder, true, release, files, issues)) return false;
        var subs = Read(folder, () => folder.EnumerateDirectories("*", LocalOnly), issues);
        if (subs is null) return false;
        subfolders = subs;
        foreach (var sub in subs)
        {
            if (settings.Recognition.BinaryDirectories.Contains(sub.Name))
            {
                if (!AddFiles(sub, true, release, files, issues)) return false;
                var arches = Read(sub, () => sub.EnumerateDirectories("*", LocalOnly), issues);
                if (arches is null) return false;
                foreach (var arch in arches.Where(a => DiscoverySignals.IsArchitecture(a.Name, settings)))
                    if (!AddFiles(arch, true, release, files, issues)) return false;
            }
            // Read interface evidence without treating executables as launch locations.
            else if (settings.Recognition.InterfaceDirectories.Contains(sub.Name))
            {
                var targets = Read(sub, () => sub.EnumerateFiles("*", LocalOnly)
                    .Where(file => DiscoverySignals.IsNonLaunchEvidence(file.Name, settings)), issues);
                if (targets is null) return false;
                foreach (var target in targets) files.Add(new(target.FullName, false, release));
            }
            else if ((settings.Folders.Support.Contains(sub.Name) || DiscoverySignals.IsArchitecture(sub.Name, settings)) &&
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

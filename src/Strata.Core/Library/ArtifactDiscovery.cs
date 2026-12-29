using CORE.Modules;

namespace CORE.Library;

public enum DiscoveredArtifactKind { WindowsPackage, PackageArchive, Plugin, Extension, NuGetPackage }
public sealed record DiscoveredArtifact(string Path, DiscoveredArtifactKind Kind, string[] Evidence);

internal interface IArtifactSource : IStrataModule
{
    DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates, List<DiscoveryIssue>? issues);
}

internal sealed class CollectionArtifactSource() : StrataModule(ModuleRegistry.ArtifactModule,
    "Collection artifacts", ModuleKind.Source, "Finds package and plugin filename hints during browsing."), IArtifactSource
{
    public DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates, List<DiscoveryIssue>? issues) =>
        ArtifactDiscovery.Scan(roots, candidates, issues);
}
// Name and context hints only. This scanner never reads package contents or loads plugins.
internal static class ArtifactDiscovery
{
    private static readonly HashSet<string> PluginFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Plugins", "VSTPlugins", "VST2", "VST3"
    };
    private static readonly HashSet<string> ArtifactFolders = new(PluginFolders, StringComparer.OrdinalIgnoreCase)
    {
        "Extensions"
    };
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    internal static DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates,
        List<DiscoveryIssue>? issues)
    {
        var results = new Dictionary<string, DiscoveredArtifact>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in roots.Concat(candidates.Select(c => c.Path)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var directory = new DirectoryInfo(path);
            ScanDirectory(directory, PluginFolders.Contains(directory.Name), ArtifactFolders.Contains(directory.Name), true);
        }
        return results.Values.OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToArray();

        void ScanDirectory(DirectoryInfo directory, bool pluginContext, bool nestedPluginFolder, bool allowAddonScan)
        {
            if (!visited.Add(directory.FullName)) return;
            FileSystemInfo[] entries;
            try
            {
                if ((File.GetAttributes(directory.FullName) & FileAttributes.ReparsePoint) != 0) return;
                entries = directory.EnumerateFileSystemInfos("*", LocalOnly).ToArray();
            }
            catch (Exception ex) when (issues != null && ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(directory.FullName, ex.Message));
                return;
            }

            var files = entries.OfType<FileInfo>().ToArray();
            bool Has(string name) => files.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (Has("AppxManifest.xml") && Has("AppxBlockMap.xml"))
                results[directory.FullName] = new(directory.FullName, DiscoveredArtifactKind.WindowsPackage,
                    ["AppxManifest.xml", "AppxBlockMap.xml"]);
            if (Has("extension.vsixmanifest") &&
                (Has("[Content_Types].xml") || files.Any(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))))
                results[directory.FullName] = new(directory.FullName, DiscoveredArtifactKind.Extension,
                    ["extension.vsixmanifest", Has("[Content_Types].xml") ? "[Content_Types].xml" : "Assembly filename present"]);

            foreach (var entry in entries)
            {
                var ext = entry.Extension;
                if (entry is FileInfo && (ext.Equals(".msix", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".appx", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".msixbundle", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".appxbundle", StringComparison.OrdinalIgnoreCase)))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.PackageArchive, [$"Filename extension: {ext}"]);
                else if (entry is FileInfo && ext.Equals(".nupkg", StringComparison.OrdinalIgnoreCase))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.NuGetPackage, ["Filename extension: .nupkg"]);
                else if (pluginContext && (ext.Equals(".vst3", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".vst", StringComparison.OrdinalIgnoreCase)))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.Plugin,
                        [$"Plugin directory context: {directory.Name}", $"Filename extension: {ext}"]);
                else if (allowAddonScan && !nestedPluginFolder && entry is DirectoryInfo sub && ArtifactFolders.Contains(sub.Name))
                    ScanDirectory(sub, PluginFolders.Contains(sub.Name), true, true);
                else if (allowAddonScan && nestedPluginFolder && entry is DirectoryInfo addon)
                    ScanDirectory(addon, false, false, false);
            }
        }
    }
}
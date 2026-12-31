using CORE.Modules;
using CORE.Plugins.Configuration;
using System.IO.Enumeration;

namespace CORE.Library;

// Name and context hints only. This scanner never reads package contents or loads plugins.
internal static class ArtifactDiscovery
{
    private static bool IsArtifactFolder(string name, PluginSettings settings) =>
        settings.Folders.Plugin.Contains(name) || settings.Folders.Artifact.Contains(name) ||
        settings.ArtifactRules.Any(r => string.Equals(r.Folder, name, StringComparison.OrdinalIgnoreCase));
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    internal static DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates,
        List<DiscoveryIssue>? issues, PluginSettings settings)
    {
        var results = new Dictionary<string, DiscoveredArtifact>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in roots.Concat(candidates.Select(c => c.Path)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var directory = new DirectoryInfo(path);
            ScanDirectory(directory, settings.Folders.Plugin.Contains(directory.Name), IsArtifactFolder(directory.Name, settings), true);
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
            var artifacts = settings.Artifacts;
            if (artifacts.PackageFiles.All(Has))
                results[directory.FullName] = new(directory.FullName, DiscoveredArtifactKind.WindowsPackage,
                    [.. artifacts.PackageFiles]);
            if (Has(artifacts.ExtensionManifest) &&
                (Has(artifacts.ExtensionContentTypes) || files.Any(f => f.Extension.Equals(artifacts.AssemblyExtension, StringComparison.OrdinalIgnoreCase))))
                results[directory.FullName] = new(directory.FullName, DiscoveredArtifactKind.Extension,
                    [artifacts.ExtensionManifest, Has(artifacts.ExtensionContentTypes) ? artifacts.ExtensionContentTypes : "Assembly filename present"]);

            foreach (var entry in entries)
            {
                var ext = entry.Extension;
                if (entry is FileInfo && artifacts.PackageExtensions.Contains(ext))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.PackageArchive, [$"Filename extension: {ext}"]);
                else if (entry is FileInfo && artifacts.NugetExtensions.Contains(ext))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.NuGetPackage, [$"Filename extension: {ext}"]);
                else if (pluginContext && artifacts.PluginExtensions.Contains(ext))
                    results[entry.FullName] = new(entry.FullName, DiscoveredArtifactKind.Plugin,
                        [$"Plugin directory context: {directory.Name}", $"Filename extension: {ext}"]);
                else if (allowAddonScan && !nestedPluginFolder && entry is DirectoryInfo sub && IsArtifactFolder(sub.Name, settings))
                    ScanDirectory(sub, settings.Folders.Plugin.Contains(sub.Name), true, true);
                else if (allowAddonScan && nestedPluginFolder && entry is DirectoryInfo addon)
                    ScanDirectory(addon, false, false, false);

                foreach (var rule in settings.ArtifactRules)
                    if ((rule.Folder is null || rule.Folder.Equals(directory.Name, StringComparison.OrdinalIgnoreCase)) &&
                        FileSystemName.MatchesSimpleExpression(rule.File, entry.Name, ignoreCase: true))
                        results.TryAdd(entry.FullName, new(entry.FullName, rule.Kind,
                            [$"Configured artifact rule: {rule.Id}", $"Name: {entry.Name}"]));
            }
        }
    }
}

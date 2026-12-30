using System.Text.Json.Serialization;
using CORE.Library;

namespace CORE.Indexing;

[JsonConverter(typeof(JsonStringEnumConverter<IndexedRecognitionKind>))]
public enum IndexedRecognitionKind { ProductCandidate, PossibleProduct, Component, Unresolved }

public sealed record IndexedExecutableEvidence(string Path,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ExecutableRole>))] ExecutableRole Role,
    string[] Evidence);
public sealed record IndexedRecognitionEvidence(string Path, IndexedRecognitionKind Classification,
    string Status, string Uncertainty, string Disposition, string? MainExecutable,
    IndexedExecutableEvidence[] Executables, string[] Reasons, bool Stale, bool Incomplete);

/// <summary>Recognize candidate folders from saved direct file observations only.</summary>
public static class IndexedRecognition
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> Support = new(Paths)
    {
        "Updater", "Update", "Support", "Tools", "Plugins", "Extensions", "Addons",
        "redist", "runtimes", "drivers", "services"
    };

    public static IndexedRecognitionEvidence[] Build(PathIndexDocument index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var roots = index.Roots.ToHashSet(Paths);
        var directories = index.Entries.Where(e => e.IsDirectory).ToDictionary(e => e.Path, Paths);
        var files = index.Entries.Where(e => !e.IsDirectory && Path.GetDirectoryName(e.Path) != null)
            .ToLookup(e => Path.GetDirectoryName(e.Path)!, Paths);
        var architectureFiles = index.Entries.Where(e => !e.IsDirectory && !e.Stale &&
                Path.GetExtension(e.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                Path.GetDirectoryName(e.Path) is string d && DiscoverySignals.IsArchitecture(Path.GetFileName(d)) &&
                Path.GetDirectoryName(d) != null)
            .ToLookup(e => Path.GetDirectoryName(Path.GetDirectoryName(e.Path)!)!, Paths);
        var filesByPath = index.Entries.Where(e => !e.IsDirectory &&
                (e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.EndsWith(".exe.manifest", StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(e => e.Path, Paths);
        // A matching filename in version-shaped sibling directories is release evidence only.
        var versions = index.Entries.Where(e => !e.IsDirectory && !e.Stale &&
                Path.GetExtension(e.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Entry: e, Directory: Path.GetDirectoryName(e.Path)))
            .Where(x => x.Directory != null && DiscoverySignals.IsVersion(Path.GetFileName(x.Directory)) &&
                Path.GetDirectoryName(x.Directory) != null)
            .GroupBy(x => (Parent: Path.GetDirectoryName(x.Directory!)!.ToUpperInvariant(),
                Name: Path.GetFileName(x.Entry.Path).ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).OrderBy(e => e.Path, Paths).ToArray());
        var issuePaths = index.Issues.Select(i => i.Path).ToHashSet(Paths);
        var issueAncestors = index.Issues.SelectMany(i => Ancestors(i.Path)).ToHashSet(Paths);
        var launchFolders = files.Where(g => g.Any(f => DiscoverySignals.IsApplicationExecutable(f.Path)))
            .Select(g => g.Key).ToHashSet(Paths);
        var results = new List<IndexedRecognitionEvidence>();
        foreach (var group in files)
        {
            var path = group.Key;
            var ancestry = Ancestors(path).ToArray();
            var root = ancestry.FirstOrDefault(roots.Contains);
            if (root == null) continue;
            var boundedAncestry = ancestry.TakeWhile(p => !Paths.Equals(p, root)).Append(root).ToArray();
            var direct = group.ToArray();
            if (!direct.Any(f => Path.GetExtension(f.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                    DiscoverySignals.IsGameMarker(f.Path) ||
                    Path.GetFileName(f.Path).Equals("AppxManifest.xml", StringComparison.OrdinalIgnoreCase))) continue;
            var relative = Path.GetRelativePath(root, path);
            var segments = relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parentPath = Path.GetDirectoryName(path);
            var parentNames = files[parentPath ?? ""].Where(p => !p.Stale && Path.GetExtension(p.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetFileName(p.Path)).ToHashSet(Paths);
            var architectureCopy = DiscoverySignals.IsArchitecture(Path.GetFileName(path)) && parentPath != null &&
                Paths.Equals(Ancestors(parentPath).FirstOrDefault(roots.Contains), root);
            var support = segments.Any(Support.Contains);
            var depth = Math.Max(1, segments.Length);
            var parentLaunch = boundedAncestry.Skip(1).Any(launchFolders.Contains);
            var candidate = new CandidateFolder(path, direct.Select(f => new CandidateFile(f.Path, !support &&
                !(architectureCopy && parentNames.Contains(Path.GetFileName(f.Path)))))
                .Concat(architectureFiles[path].Where(f => Paths.Equals(Ancestors(f.Path).FirstOrDefault(roots.Contains), root))
                    .Select(f => new CandidateFile(f.Path, false))).ToArray(),
                depth, parentLaunch);
            var recognized = ApplicationDiscovery.Recognize(candidate);
            var stale = direct.Any(f => f.Stale) || boundedAncestry.Any(p => directories.TryGetValue(p, out var d) && d.Stale) ||
                boundedAncestry.Skip(1).Any(p => files[p].Any(f => f.Stale && DiscoverySignals.IsApplicationExecutable(f.Path)));
            var incomplete = !directories.ContainsKey(path) || issueAncestors.Contains(path) || boundedAncestry.Any(issuePaths.Contains);
            var hypotheses = recognized.ProductHypotheses.ToDictionary(h => h.EntryPoint, Paths);
            var reasons = new List<string>();
            var executables = recognized.ExecutableHypotheses.Where(e => Paths.Equals(Path.GetDirectoryName(e.Path), path)).Select(e =>
            {
                var evidence = hypotheses[e.Path].Evidence.ToList();
                var role = e.Role;
                if (filesByPath.TryGetValue(e.Path + ".manifest", out var manifest) && !manifest.Stale &&
                    filesByPath.TryGetValue(e.Path + ".config", out var config) && !config.Stale)
                    reasons.Add("ExecutableSidecarPair");
                foreach (var (suffix, label, reason) in new[]
                {
                    (".manifest", "Adjacent executable manifest: ", "ExecutableManifestSidecar"),
                    (".config", "Adjacent executable configuration: ", "ExecutableConfigSidecar")
                })
                {
                    if (!filesByPath.TryGetValue(e.Path + suffix, out var sidecar)) continue;
                    evidence.Add(label + sidecar.Path + (sidecar.Stale ? " (stale)" : ""));
                    if (!sidecar.Stale) reasons.Add(reason);
                }
                var parent = Path.GetDirectoryName(path);
                if (filesByPath.TryGetValue(e.Path, out var executable) && !executable.Stale && parent != null &&
                    DiscoverySignals.IsVersion(Path.GetFileName(path)) &&
                    versions.TryGetValue((parent.ToUpperInvariant(), Path.GetFileName(e.Path).ToUpperInvariant()), out var siblings))
                {
                    var sibling = siblings.FirstOrDefault(s => !Paths.Equals(Path.GetDirectoryName(s.Path), path) &&
                        Paths.Equals(Ancestors(s.Path).FirstOrDefault(roots.Contains), root));
                    if (sibling != null)
                    {
                        evidence.Add("Matching version-shaped sibling executable: " + sibling.Path);
                        reasons.Add("VersionSiblingExecutable");
                        if (role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct)
                            role = ExecutableRole.ReleaseCandidate;
                    }
                }
                return new IndexedExecutableEvidence(e.Path, role, evidence.ToArray());
            }).ToArray();
            var marker = recognized.Status == DiscoveryStatus.Installed || candidate.Files.Any(f => f.LaunchLocation &&
                (DiscoverySignals.IsUninstaller(f.Path) || DiscoverySignals.IsGameMarker(f.Path)));
            var localFiles = candidate.Files.DistinctBy(f => f.Path, Paths).ToDictionary(f => f.Path, Paths);
            var technical = DiscoverySignals.IsTechnicalContext(path);
            var bundles = executables.Where(e => DiscoverySignals.HasManagedBundle(e.Path, localFiles)).ToArray();
            var managed = executables.Any(e => e.Role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct &&
                DiscoverySignals.IsManagedProductCandidate(e.Path, path, localFiles));
            var possible = executables.Any(e => e.Role is ExecutableRole.MainCandidate or
                ExecutableRole.PossibleProduct or ExecutableRole.ReleaseCandidate);
            var blockedManaged = bundles.Length > 0 && !managed && !marker &&
                recognized.Status == DiscoveryStatus.InsufficientEvidence;
            var kind = stale || incomplete || blockedManaged || recognized.Ambiguous ? IndexedRecognitionKind.Unresolved :
                (marker || managed) && recognized.Status != DiscoveryStatus.InsufficientEvidence && recognized.MainExecutable != null
                    ? IndexedRecognitionKind.ProductCandidate :
                possible ? IndexedRecognitionKind.PossibleProduct :
                executables.Length > 0 ? IndexedRecognitionKind.Component : IndexedRecognitionKind.Unresolved;
            if (marker) reasons.Add("IndependentProductMarker");
            if (bundles.Length > 0) reasons.Add("ManagedEntryPointSidecars");
            if (bundles.Any(e => !DiscoverySignals.ManagedMatchesFolder(e.Path, path)))
                reasons.Add("ManagedStemMismatch");
            if (technical) reasons.Add("TechnicalContext");
            if (executables.Any(e => e.Role == ExecutableRole.MainCandidate)) reasons.Add("FolderNameMatch");
            if (parentLaunch) reasons.Add("AncestorExecutable");
            if (support) reasons.Add("SupportLocation");
            if (executables.Any(e => e.Role == ExecutableRole.Maintenance) &&
                executables.All(e => e.Role is ExecutableRole.Maintenance or ExecutableRole.PossibleComponent))
                reasons.Add("MaintenanceOnly");
            if (stale) reasons.Add("StaleEvidence");
            if (incomplete) reasons.Add("CoverageIssue");
            var architecturePair = recognized.MainExecutable != null &&
                (depth == 1 || Path.GetFileName(path).EndsWith("portable", StringComparison.OrdinalIgnoreCase)) &&
                Paths.Equals(Path.GetFileNameWithoutExtension(recognized.MainExecutable), DiscoverySignals.ProductStem(Path.GetFileName(path))) &&
                architectureFiles[path].Any(f => Paths.Equals(Path.GetFileName(f.Path), Path.GetFileName(recognized.MainExecutable)) &&
                Paths.Equals(Ancestors(f.Path).FirstOrDefault(roots.Contains), root));
            var main = !stale && !incomplete && !recognized.Ambiguous && (managed || marker || architecturePair) &&
                recognized.MainExecutable != null && !DiscoverySignals.IsAuxiliary(recognized.MainExecutable) &&
                executables.Count(e => e.Role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct) == 1
                ? recognized.MainExecutable : null;
            results.Add(new(path, kind, recognized.Status.ToString(), recognized.Uncertainty.ToString(),
                recognized.Disposition.ToString(), main, executables, reasons.Distinct().ToArray(), stale, incomplete));
        }
        return results.OrderBy(r => r.Path, Paths).ToArray();
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p)) yield return p;
    }
}

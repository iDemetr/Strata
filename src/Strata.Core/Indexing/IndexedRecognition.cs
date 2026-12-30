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
            var support = segments.Any(Support.Contains);
            var depth = Math.Max(1, segments.Length);
            var parentLaunch = boundedAncestry.Skip(1).Any(launchFolders.Contains);
            var candidate = new CandidateFolder(path, direct.Select(f => new CandidateFile(f.Path, !support)).ToArray(),
                depth, parentLaunch);
            var recognized = ApplicationDiscovery.Recognize(candidate);
            var stale = direct.Any(f => f.Stale) || boundedAncestry.Any(p => directories.TryGetValue(p, out var d) && d.Stale) ||
                boundedAncestry.Skip(1).Any(p => files[p].Any(f => f.Stale && DiscoverySignals.IsApplicationExecutable(f.Path)));
            var incomplete = !directories.ContainsKey(path) || issueAncestors.Contains(path) || boundedAncestry.Any(issuePaths.Contains);
            var hypotheses = recognized.ProductHypotheses.ToDictionary(h => h.EntryPoint, Paths);
            var executables = recognized.ExecutableHypotheses.Select(e =>
                new IndexedExecutableEvidence(e.Path, e.Role, hypotheses[e.Path].Evidence)).ToArray();
            var marker = candidate.Files.Any(f => f.LaunchLocation &&
                (DiscoverySignals.IsUninstaller(f.Path) || DiscoverySignals.IsGameMarker(f.Path)));
            var localFiles = candidate.Files.DistinctBy(f => f.Path, Paths).ToDictionary(f => f.Path, Paths);
            var managed = executables.Any(e => e.Role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct &&
                !DiscoverySignals.IsAuxiliary(e.Path) && DiscoverySignals.HasManagedBundle(e.Path, localFiles));
            var possible = executables.Any(e => e.Role is ExecutableRole.MainCandidate or
                ExecutableRole.PossibleProduct or ExecutableRole.ReleaseCandidate);
            var kind = stale || incomplete || recognized.Ambiguous ? IndexedRecognitionKind.Unresolved :
                (marker || managed) && recognized.Status != DiscoveryStatus.InsufficientEvidence && recognized.MainExecutable != null
                    ? IndexedRecognitionKind.ProductCandidate :
                possible ? IndexedRecognitionKind.PossibleProduct :
                executables.Length > 0 ? IndexedRecognitionKind.Component : IndexedRecognitionKind.Unresolved;
            var reasons = new List<string>();
            if (marker) reasons.Add("IndependentProductMarker");
            if (managed) reasons.Add("ManagedEntryPointSidecars");
            if (executables.Any(e => e.Role == ExecutableRole.MainCandidate)) reasons.Add("FolderNameMatch");
            if (parentLaunch) reasons.Add("AncestorExecutable");
            if (support) reasons.Add("SupportLocation");
            if (stale) reasons.Add("StaleEvidence");
            if (incomplete) reasons.Add("CoverageIssue");
            results.Add(new(path, kind, recognized.Status.ToString(), recognized.Uncertainty.ToString(),
                recognized.Disposition.ToString(), recognized.MainExecutable, executables, reasons.ToArray(), stale, incomplete));
        }
        return results.OrderBy(r => r.Path, Paths).ToArray();
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p)) yield return p;
    }
}

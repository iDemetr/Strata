using System.Text.Json.Serialization;
using CORE.Library;
using CORE.Plugins.Configuration;

namespace CORE.Indexing;

[JsonConverter(typeof(JsonStringEnumConverter<IndexedRecognitionKind>))]
public enum IndexedRecognitionKind { ProductCandidate, PossibleProduct, Component, Unresolved }

public sealed record IndexedExecutableEvidence(string Path,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ExecutableRole>))] ExecutableRole Role,
    string[] Evidence);
public sealed record IndexedRecognitionEvidence(string Path, IndexedRecognitionKind Classification,
    string Status, string Uncertainty, string Disposition, string? MainExecutable,
    IndexedExecutableEvidence[] Executables, string[] Reasons, bool Stale, bool Incomplete);
public sealed record IndexedLaunchResult(string Folder, LaunchRecommendation? Recommendation, string? Blocked);

/// <summary>Recognize candidate folders from saved direct file observations only.</summary>
public static class IndexedRecognition
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static IEnumerable<IndexedFileEvidence> Evidence(PathIndexDocument index, string query)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        var lookup = new IndexedFileEvidenceLookup(index);
        foreach (var entry in index.Entries.Where(e => !e.IsDirectory &&
            (e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
             e.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))))
        {
            var item = lookup.Describe(entry);
            if (item.Path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Reasons.Any(r => r.Contains(query, StringComparison.OrdinalIgnoreCase)))
                yield return item;
        }
    }

    /// <summary>Explain one observed folder without opening any indexed path.</summary>
    public static LaunchRecommendation Recommend(PathIndexDocument index, string folder) =>
        Recommend(index, folder, PluginSettings.Current);

    internal static LaunchRecommendation Recommend(PathIndexDocument index, string folder, PluginSettings settings)
    {
        var lookup = new IndexedFileEvidenceLookup(index);
        return RecommendCore(index, ResolveFolder(lookup, folder), settings, index.Entries, lookup);
    }

    private static string ResolveFolder(IndexedFileEvidenceLookup lookup, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Expected an absolute indexed folder.");
        folder = lookup.ResolveScope(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), out var available);
        if (!available) throw new InvalidOperationException("Volume unavailable or coverage incomplete for the selected folder.");
        return folder;
    }

    /// <summary>Explain each distinct executable folder and any additional requested folders.</summary>
    public static IndexedLaunchResult[] RecommendAll(PathIndexDocument index, IEnumerable<string>? additionalFolders = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        var settings = PluginSettings.Current;
        var lookup = new IndexedFileEvidenceLookup(index);
        var folders = index.Entries.Where(e => !e.IsDirectory && e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(e => Path.GetDirectoryName(e.Path)).OfType<string>()
            .Concat(additionalFolders ?? []).Distinct(Paths).Order(Paths).ToArray();
        var results = new IndexedLaunchResult[folders.Length];
        var requests = new List<(int Position, string Folder)>();
        var buckets = new Dictionary<string, List<IndexEntry>>(Paths);
        for (var i = 0; i < folders.Length; i++)
        {
            try
            {
                var folder = ResolveFolder(lookup, folders[i]);
                requests.Add((i, folder));
                buckets.TryAdd(folder, []);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                results[i] = new(folders[i], null, ex.Message);
            }
        }

        // Preserve snapshot order, including the first blocking observation. Only ancestors
        // and parent EXEs of architecture copies can affect a view from outside its subtree.
        var ancestors = buckets.Keys.SelectMany(folder => Ancestors(folder).Skip(1)
            .Select(path => (path, folder))).ToLookup(x => x.path, x => buckets[x.folder], Paths);
        var peers = buckets.Keys.Where(folder => DiscoverySignals.IsArchitecture(Path.GetFileName(folder), settings))
            .ToLookup(folder => Path.GetDirectoryName(folder), folder => buckets[folder], Paths);
        var views = buckets.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var entry in index.Entries)
        {
            if (entry.IsDirectory)
                foreach (var view in ancestors[entry.Path]) view.Add(entry);
            else if (entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                foreach (var view in peers[Path.GetDirectoryName(entry.Path)]) view.Add(entry);

            // Location examines direct files, child directories and bin/architecture.
            var directory = entry.IsDirectory ? entry.Path.AsSpan() : Path.GetDirectoryName(entry.Path.AsSpan());
            for (var depth = 0; depth <= 2 && !directory.IsEmpty; depth++)
            {
                if (views.TryGetValue(directory, out var view)) view.Add(entry);
                directory = Path.GetDirectoryName(directory);
            }
        }

        foreach (var (position, folder) in requests)
        {
            try
            {
                var recommendation = RecommendCore(index, folder, settings, buckets[folder], lookup);
                results[position] = new(folders[position], recommendation, null);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                results[position] = new(folders[position], null, ex.Message);
            }
        }
        return results;
    }

    private static LaunchRecommendation RecommendCore(PathIndexDocument index, string folder,
        PluginSettings settings, IEnumerable<IndexEntry> entries, IndexedFileEvidenceLookup lookup)
    {
        var supportDirectories = settings.Recognition.SupportDirectories;
        var ancestors = Ancestors(folder).ToArray();
        var root = ancestors.FirstOrDefault(p => index.Roots.Contains(p, Paths))
            ?? throw new ArgumentException("Folder outside the index.");
        var scope = ancestors.TakeWhile(p => !Paths.Equals(p, root)).Append(root).ToHashSet(Paths);
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        bool Below(string path) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        if (index.Issues.Any(i => scope.Contains(i.Path) || Below(i.Path)))
            throw new InvalidOperationException("Coverage issue in the selected scope.");

        var parentPath = Path.GetDirectoryName(folder);
        var architectureCopy = !Paths.Equals(root, folder) && DiscoverySignals.IsArchitecture(Path.GetFileName(folder), settings);
        var peers = new HashSet<string>(Paths);
        var candidates = new List<CandidateFile>();
        var observed = new HashSet<string>(Paths);
        var required = new HashSet<string>(scope, Paths);
        var otherRoots = index.Roots.Where(Below).ToHashSet(Paths);
        var support = scope.Any(p => !Paths.Equals(p, root) && supportDirectories.Contains(Path.GetFileName(p)));

        // A null location is outside this product. False retains a component hypothesis.
        bool? Location(string directory)
        {
            if (Paths.Equals(directory, folder)) return true;
            if (otherRoots.Contains(directory)) return null;
            var parent = Path.GetDirectoryName(directory);
            var name = Path.GetFileName(directory);
            if (parent != null && Paths.Equals(Path.GetDirectoryName(parent), folder) &&
                settings.Recognition.BinaryDirectories.Contains(Path.GetFileName(parent)) &&
                !otherRoots.Contains(parent) && DiscoverySignals.IsArchitecture(name, settings))
                return true;
            if (!Paths.Equals(parent, folder)) return null;
            if (settings.Recognition.BinaryDirectories.Contains(name)) return true;
            if (settings.Recognition.InterfaceDirectories.Contains(name) || DiscoverySignals.IsArchitecture(name, settings) || supportDirectories.Contains(name))
                return false;
            return null;
        }

        foreach (var entry in entries)
        {
            if (!Below(entry.Path))
            {
                if (entry.IsDirectory && scope.Contains(entry.Path))
                {
                    if (entry.Stale) throw new InvalidOperationException("Stale ancestor or folder.");
                    observed.Add(entry.Path);
                }
                if (architectureCopy && !entry.IsDirectory && !entry.Stale &&
                    entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    Paths.Equals(Path.GetDirectoryName(entry.Path), parentPath))
                    peers.Add(Path.GetFileName(entry.Path));
                continue;
            }
            var directory = entry.IsDirectory ? entry.Path : Path.GetDirectoryName(entry.Path)!;
            if (Location(directory) is not bool launch) continue;
            if (entry.Stale) throw new InvalidOperationException("Stale launch evidence.");
            if (entry.IsDirectory) observed.Add(directory);
            else
            {
                required.Add(directory);
                var binaryParent = Path.GetDirectoryName(directory);
                if (binaryParent != null && Paths.Equals(Path.GetDirectoryName(binaryParent), folder) &&
                    settings.Recognition.BinaryDirectories.Contains(Path.GetFileName(binaryParent))) required.Add(binaryParent);
                if (launch || DiscoverySignals.IsNonLaunchEvidence(entry.Path, settings))
                    candidates.Add(new(entry.Path, launch && !support));
            }
        }
        if (!observed.Contains(folder)) throw new ArgumentException("Folder absent from the index.");
        if (!required.IsSubsetOf(observed)) throw new InvalidOperationException("Incomplete launch coverage.");
        if (peers.Count > 0)
            for (var i = 0; i < candidates.Count; i++)
                if (Paths.Equals(Path.GetDirectoryName(candidates[i].Path), folder) &&
                    peers.Contains(Path.GetFileName(candidates[i].Path)))
                    candidates[i] = candidates[i] with { LaunchLocation = false };
        var observation = ApplicationDiscovery.Recognize(new(folder, candidates, Math.Max(1, scope.Count - 1)), settings);
        var ranking = LaunchRanking.Explain(observation, settings);
        var metadata = new Dictionary<string, ExecutableMetadata>(Paths);
        foreach (var alternative in ranking.Alternatives)
            if (lookup.CurrentPe(alternative.Path) is { } pe) metadata[alternative.Path] = pe;
        var explained = ranking with
        {
            Alternatives = ranking.Alternatives.Select(a => a with
            {
                Reasons = [.. a.Reasons, .. lookup.ForExecutable(a.Path, observation.Name, settings)]
            }).ToArray()
        };
        var peRanked = PeLaunchRanking.Apply(observation, explained, metadata, settings);
        return ShortcutRanking.Apply(observation, ranking, peRanked, lookup);
    }

    public static IndexedRecognitionEvidence[] Build(PathIndexDocument index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return Build(index, new IndexedFileEvidenceLookup(index), PluginSettings.Current);
    }

    internal static bool IsSignal(string path, PluginSettings settings) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        DiscoverySignals.IsGameMarker(path, settings) || DiscoverySignals.IsPlatformApi(path, settings) ||
        DiscoverySignals.IsPackageMarker(path, settings);

    internal static IndexedRecognitionEvidence[] Build(PathIndexDocument index, IndexedFileEvidenceLookup metadata) =>
        Build(index, metadata, PluginSettings.Current);

    internal static IndexedRecognitionEvidence[] Build(PathIndexDocument index, IndexedFileEvidenceLookup metadata,
        PluginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(settings);
        var supportDirectories = settings.Recognition.SupportDirectories;
        var roots = index.Roots.ToHashSet(Paths);
        var directories = index.Entries.Where(e => e.IsDirectory).ToDictionary(e => e.Path, Paths);
        // Only folders with a recognition signal are inspected. Keep every direct
        // file in those folders: sidecars, package names and stale files matter.
        var signalFolders = index.Entries.Where(e => !e.IsDirectory && IsSignal(e.Path, settings))
            .Select(e => Path.GetDirectoryName(e.Path)).OfType<string>().ToHashSet(Paths);
        var signals = signalFolders.GetAlternateLookup<ReadOnlySpan<char>>();
        var files = index.Entries.Where(e => !e.IsDirectory &&
                signals.Contains(Path.GetDirectoryName(e.Path.AsSpan())))
            .ToLookup(e => Path.GetDirectoryName(e.Path)!, Paths);
        var architectureFiles = index.Entries.Where(e => !e.IsDirectory && !e.Stale &&
                Path.GetExtension(e.Path.AsSpan()).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                Path.GetDirectoryName(e.Path) is string d && DiscoverySignals.IsArchitecture(Path.GetFileName(d), settings) &&
                Path.GetDirectoryName(d) != null)
            .ToLookup(e => Path.GetDirectoryName(Path.GetDirectoryName(e.Path)!)!, Paths);
        var filesByPath = index.Entries.Where(e => !e.IsDirectory &&
                (e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase) ||
                 e.Path.EndsWith(".exe.manifest", StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(e => e.Path, Paths);
        // A matching filename in version-shaped sibling directories is release evidence only.
        var versions = index.Entries.Where(e => !e.IsDirectory && !e.Stale &&
                Path.GetExtension(e.Path.AsSpan()).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Entry: e, Directory: Path.GetDirectoryName(e.Path)))
            .Where(x => x.Directory != null && DiscoverySignals.IsVersion(Path.GetFileName(x.Directory), settings) &&
                Path.GetDirectoryName(x.Directory) != null)
            .GroupBy(x => (Parent: Path.GetDirectoryName(x.Directory!)!.ToUpperInvariant(),
                Name: Path.GetFileName(x.Entry.Path).ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).OrderBy(e => e.Path, Paths).ToArray());
        var issuePaths = index.Issues.Select(i => i.Path).ToHashSet(Paths);
        var issueAncestors = index.Issues.SelectMany(i => Ancestors(i.Path)).ToHashSet(Paths);
        var launchFolders = files.Where(g => g.Any(f => DiscoverySignals.IsApplicationExecutable(f.Path, settings)))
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
                    DiscoverySignals.IsGameMarker(f.Path, settings) || DiscoverySignals.IsPlatformApi(f.Path, settings) ||
                    DiscoverySignals.IsPackageMarker(f.Path, settings))) continue;
            var relative = Path.GetRelativePath(root, path);
            var segments = relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parentPath = Path.GetDirectoryName(path);
            var parentNames = files[parentPath ?? ""].Where(p => !p.Stale && Path.GetExtension(p.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetFileName(p.Path)).ToHashSet(Paths);
            var architectureCopy = DiscoverySignals.IsArchitecture(Path.GetFileName(path), settings) && parentPath != null &&
                Paths.Equals(Ancestors(parentPath).FirstOrDefault(roots.Contains), root);
            var support = segments.Any(supportDirectories.Contains);
            var depth = Math.Max(1, segments.Length);
            var parentLaunch = boundedAncestry.Skip(1).Any(launchFolders.Contains);
            // Only architecture directories with an executable can corroborate a parent.
            // Include their artifact names so recognition can distinguish nested components.
            var architectureDirectories = architectureFiles[path]
                .Where(f => Paths.Equals(Ancestors(f.Path).FirstOrDefault(roots.Contains), root))
                .Select(f => Path.GetDirectoryName(f.Path)!).Distinct(Paths).ToArray();
            var architectureEvidence = architectureDirectories.SelectMany(d => files[d])
                .Where(f => DiscoverySignals.IsNonLaunchEvidence(f.Path, settings)).ToArray();
            var candidate = new CandidateFolder(path, direct.Select(f => new CandidateFile(f.Path, !support &&
                !(architectureCopy && parentNames.Contains(Path.GetFileName(f.Path)))))
                .Concat(architectureEvidence
                    .Select(f => new CandidateFile(f.Path, false))).ToArray(),
                depth, parentLaunch);
            var recognized = ApplicationDiscovery.Recognize(candidate, settings);
            var stale = direct.Any(f => f.Stale) || boundedAncestry.Any(p => directories.TryGetValue(p, out var d) && d.Stale) ||
                boundedAncestry.Skip(1).Any(p => files[p].Any(f => f.Stale && DiscoverySignals.IsApplicationExecutable(f.Path, settings)));
            var incomplete = !directories.ContainsKey(path) || issueAncestors.Contains(path) || boundedAncestry.Any(issuePaths.Contains);
            var hypotheses = recognized.ProductHypotheses.ToDictionary(h => h.EntryPoint, Paths);
            var reasons = new List<string>();
            var executables = recognized.ExecutableHypotheses.Where(e => Paths.Equals(Path.GetDirectoryName(e.Path), path)).Select(e =>
            {
                var evidence = hypotheses[e.Path].Evidence.ToList();
                evidence.AddRange(metadata.ForExecutable(e.Path, Path.GetFileName(path), settings));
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
                    var description = label + sidecar.Path;
                    if (sidecar.Stale) evidence.Remove(description);
                    if (!evidence.Contains(description))
                        evidence.Add(description + (sidecar.Stale ? " (stale)" : ""));
                    if (!sidecar.Stale) reasons.Add(reason);
                }
                var parent = Path.GetDirectoryName(path);
                if (filesByPath.TryGetValue(e.Path, out var executable) && !executable.Stale && parent != null &&
                    DiscoverySignals.IsVersion(Path.GetFileName(path), settings) &&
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
                (DiscoverySignals.IsUninstaller(f.Path, settings) || DiscoverySignals.IsGameMarker(f.Path, settings)));
            var localFiles = candidate.Files.DistinctBy(f => f.Path, Paths).ToDictionary(f => f.Path, Paths);
            var technical = DiscoverySignals.IsTechnicalContext(path, settings);
            var bundles = executables.Where(e => DiscoverySignals.HasManagedBundle(e.Path, localFiles)).ToArray();
            var managed = executables.Any(e => e.Role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct &&
                DiscoverySignals.IsManagedProductCandidate(e.Path, path, localFiles, settings));
            var possible = executables.Any(e => e.Role is ExecutableRole.MainCandidate or
                ExecutableRole.PossibleProduct or ExecutableRole.ReleaseCandidate);
            var blockedManaged = bundles.Length > 0 && !managed && !marker &&
                recognized.Status == DiscoveryStatus.InsufficientEvidence;
            var kind = stale || incomplete || blockedManaged || recognized.Ambiguous || recognized.ExtensionLaunchConflict ||
                recognized.Disposition == DiscoveryDisposition.Package ? IndexedRecognitionKind.Unresolved :
                (marker || managed) && recognized.Status != DiscoveryStatus.InsufficientEvidence && recognized.MainExecutable != null
                    ? IndexedRecognitionKind.ProductCandidate :
                possible ? IndexedRecognitionKind.PossibleProduct :
                executables.Length > 0 ? IndexedRecognitionKind.Component : IndexedRecognitionKind.Unresolved;
            // These independent observations explain a possible product only. They
            // cannot establish installation identity or authorize a launch.
            if (kind == IndexedRecognitionKind.PossibleProduct && !technical && !support &&
                !DiscoverySignals.IsVersion(Path.GetFileName(path), settings))
            {
                var plausible = executables.Where(e => e.Role is ExecutableRole.MainCandidate or
                    ExecutableRole.PossibleProduct or ExecutableRole.ReleaseCandidate).ToArray();
                if (plausible.Length == 1)
                {
                    var exe = plausible[0].Path;
                    var pe = metadata.CurrentPe(exe);
                    var product = DiscoverySignals.Normalize(DiscoverySignals.ProductStem(Path.GetFileName(path), settings));
                    if (Paths.Equals(Path.GetDirectoryName(exe), path) &&
                        DiscoverySignals.IsApplicationExecutable(exe, settings) && !DiscoverySignals.IsAuxiliary(exe, settings) &&
                        !DiscoverySignals.IsUpdater(exe, settings) &&
                        !DiscoverySignals.IsUnresolvedMaintenanceName(exe, Path.GetFileName(path), settings) &&
                        product.Length > 0 && pe?.Product is { } name &&
                        DiscoverySignals.Normalize(name) == product &&
                        !string.IsNullOrWhiteSpace(pe.Company) &&
                        (!string.IsNullOrWhiteSpace(pe.ProductVersion) || !string.IsNullOrWhiteSpace(pe.FileVersion)) &&
                        (pe.OriginalFilename == null || Paths.Equals(pe.OriginalFilename, Path.GetFileName(exe))))
                    {
                        reasons.Add("PeProductMatchesFolder");
                        reasons.Add("PeCompanyAndVersion");
                        if (metadata.CurrentShortcuts(exe).Length > 0)
                            reasons.Add("CurrentShortcutReferencesExecutable");
                    }
                }
            }
            if (executables.Any(e => metadata.CurrentPe(e.Path)?.OriginalFilename is { } original &&
                !Paths.Equals(original, Path.GetFileName(e.Path))))
                reasons.Add("PeOriginalFilenameConflict");
            if (marker) reasons.Add("IndependentProductMarker");
            if (!stale && !incomplete && recognized.Disposition == DiscoveryDisposition.Package)
                reasons.Add("PackageManifestSet");
            if (!stale && !incomplete && recognized.ExtensionLaunchConflict)
                reasons.Add("ExtensionLaunchConflict");
            if (direct.Any(f => !f.Stale && DiscoverySignals.IsPlatformApi(f.Path, settings))) reasons.Add("PlatformApiOnlyHint");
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
                Paths.Equals(Path.GetFileNameWithoutExtension(recognized.MainExecutable), DiscoverySignals.ProductStem(Path.GetFileName(path), settings)) &&
                recognized.ExecutableHypotheses.Any(h => !h.NestedArtifact &&
                    Paths.Equals(Path.GetFileName(h.Path), Path.GetFileName(recognized.MainExecutable)) &&
                    architectureDirectories.Contains(Path.GetDirectoryName(h.Path)!, Paths) &&
                    directories.TryGetValue(Path.GetDirectoryName(h.Path)!, out var architectureDirectory) &&
                    !architectureDirectory.Stale && !issueAncestors.Contains(Path.GetDirectoryName(h.Path)!) &&
                    !architectureEvidence.Any(f => f.Stale && Paths.Equals(Path.GetDirectoryName(f.Path), Path.GetDirectoryName(h.Path))));
            var main = !stale && !incomplete && !recognized.Ambiguous && !recognized.ExtensionLaunchConflict && (managed || marker || architecturePair) &&
                recognized.MainExecutable != null && !DiscoverySignals.IsAuxiliary(recognized.MainExecutable, settings) &&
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

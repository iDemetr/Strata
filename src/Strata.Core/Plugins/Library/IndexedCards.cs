using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Configuration;
using System.IO.Enumeration;

namespace CORE.Plugins.Library;

public sealed record IndexedPackageRecord(string Identity, string Name, string? Version, string? InstallDirectory,
    string Source, DateTimeOffset ObservedUtc, string[] Evidence);
/// <summary>Caller-supplied hash observation for one indexed executable at the index epoch.</summary>
public sealed record IndexedIdentityProof(string ExecutablePath, string Sha256, DateTimeOffset ObservedUtc)
{
    /// <summary>Original catalog path when a second mount was verified alongside the indexed path.</summary>
    public string? RecordedExecutablePath { get; init; }
}
public sealed record CardEvidence(string Source, DateTimeOffset ObservedUtc, string Detail, bool Confirmed = false);
/// <summary>Untrusted source version, independent of user version and catalog identity.</summary>
public sealed record CardVersionEvidence(string Source, string ProductId, string Version, DateTimeOffset ObservedUtc);
public sealed record IndexedCardInstance(string Key, string Path, string State, string? MainExecutable,
    IndexedExecutableEvidence[] Executables, CardEvidence[] Evidence)
{
    public Guid? CatalogId { get; init; }
    public Guid? PassportId { get; init; }
    public string? Version { get; init; }
    public CardVersionEvidence[] SourceVersions { get; init; } = [];
    public DiscoveredArtifactKind[] ArtifactKinds { get; init; } = [];
    public InstallationPassport? Passport { get; init; }
}
public sealed record IndexedLibraryCard(string Key, string Name, string Kind, IndexedCardInstance[] Instances,
    CardEvidence[] Evidence);
public sealed record IndexedCardStatistics(int Cards, int Instances, int Products, int Candidates,
    int Packages, int Artifacts, int Components, int Unresolved);
public sealed record IndexedCardReport(IndexedLibraryCard[] Cards, IndexedCardStatistics Statistics,
    string[] RejectedSources);

/// <summary>Projects saved observations only. No indexed path is opened or used to authorize an action.</summary>
public static class IndexedCards
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private static HashSet<string> ApplicationFolders(ModuleRegistry? modules, PluginSettings settings) =>
        (modules?.RecognitionPackFolders() ?? Enumerable.Empty<string>())
            .Concat(settings.ApplicationRules.Select(r => r.Folder)).ToHashSet(Paths);

    internal static PathIndexDocument ReadCardEvidence(string path, ModuleRegistry modules) =>
        PathIndex.ReadProjection(path, CreateProjection(modules));

    internal static PathIndex.EntryProjection CreateProjection(ModuleRegistry modules)
    {
        var settings = modules.Settings;
        var artifacts = settings.Artifacts;
        var applications = ApplicationFolders(modules, settings);
        var folders = new HashSet<string>(Paths);
        var inspected = folders.GetAlternateLookup<ReadOnlySpan<char>>();
        var extensions = artifacts.PackageExtensions.Concat(artifacts.NugetExtensions)
            .Concat(artifacts.PluginExtensions).ToHashSet(Paths).GetAlternateLookup<ReadOnlySpan<char>>();

        // A signal can sort after its companions. Select whole direct folders first,
        // including parents consulted by application rules and recognition packs.
        void Observe(string file, bool directory)
        {
            if (directory)
            {
                if (!applications.Contains(Path.GetFileName(file))) return;
                folders.Add(file);
            }
            else if (!IndexedRecognition.IsSignal(file, settings) &&
                !Path.GetFileName(file.AsSpan()).Equals(artifacts.ExtensionManifest, StringComparison.OrdinalIgnoreCase))
                return;
            if (Path.GetDirectoryName(file) is { } parent) folders.Add(parent);
        }

        bool Retain(IndexEntry entry)
        {
            if (entry.Metadata != null || PathIndex.IsCorroborationEntry(entry)) return true;
            var file = entry.Path.AsSpan();
            var parent = Path.GetDirectoryName(file);
            if (inspected.Contains(parent) || extensions.Contains(Path.GetExtension(file))) return true;
            foreach (var rule in settings.ArtifactRules)
                if ((rule.Folder == null || Path.GetFileName(parent).Equals(rule.Folder, StringComparison.OrdinalIgnoreCase)) &&
                    FileSystemName.MatchesSimpleExpression(rule.File, Path.GetFileName(file), ignoreCase: true))
                    return true;
            return false;
        }
        return new(Observe, Retain);
    }

    public static IndexedCardReport Build(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource>? sources = null, ProductCatalog? catalog = null,
        IReadOnlyList<InstallationPassport>? passports = null, IReadOnlyList<IndexedPackageRecord>? packages = null,
        ModuleRegistry? modules = null, bool includeRegistry = false,
        IReadOnlyList<IndexedIdentityProof>? identityProofs = null, PluginSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        settings ??= modules?.Settings ?? PluginSettings.Current;
        var epoch = index.RefreshedUtc;
        var entries = new PathIndex.EntryLookup(index.Entries);
        var scopes = new PathIndex.SavedScopeResolver(index);
        var lookup = new IndexedFileEvidenceLookup(index, scopes);
        var recognition = IndexedRecognition.Build(index, lookup, settings);
        var applicationFolders = ApplicationFolders(modules, settings);
        var inspectedFolders = recognition.Select(r => r.Path).ToHashSet(Paths);
        foreach (var directory in index.Entries.Where(e => e.IsDirectory &&
                     applicationFolders.Contains(Path.GetFileName(e.Path))))
            inspectedFolders.Add(directory.Path);
        // Folder inspection needs all direct filenames, but unrelated file trees
        // do not need a second per-file index.
        var inspected = inspectedFolders.GetAlternateLookup<ReadOnlySpan<char>>();
        var files = index.Entries.Where(e => !e.IsDirectory &&
                inspected.Contains(Path.GetDirectoryName(e.Path.AsSpan())))
            .ToLookup(e => Path.GetDirectoryName(e.Path)!, Paths);
        var external = sources is { Count: > 0 }
            ? UnconventionalEvidence.Evaluate(index, sources, includeRegistry, entries, false, settings: settings)
            : new UnconventionalReport(index.Roots, index.Issues, [], [], []);
        // A current source can identify a directory even when no executable is indexed.
        // Keep that claim separate from launch evidence.
        var claims = external.Candidates.ToLookup(c => c.Directory, Paths);
        var cards = new List<IndexedLibraryCard>();
        var rejected = external.Rejected.ToList();
        var blocked = index.Issues.Select(i => i.Path)
            .Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        bool Current(string path)
        {
            if (!entries.TryGetValue(path, out var entry) || entry.Stale) return false;
            return !Blocked(path);
        }
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (blocked.Contains(p)) return true;
            return false;
        }
        bool HasParentFile(string folder, string name)
        {
            if (!PluginSettings.LiteralFileName(name)) return false;
            var parent = Path.GetDirectoryName(folder);
            if (parent == null || !Current(parent) || !entries[parent].IsDirectory) return false;
            var file = Path.Combine(parent, name);
            return Current(file) && !entries[file].IsDirectory;
        }
        CardVersionEvidence[] Versions(IEnumerable<UnconventionalCandidate> candidates) =>
            candidates.Where(c => c.CurrentSourceAndDirectory && c.Version != null)
                .Select(c => new CardVersionEvidence(c.SourcePath, c.ProductId, c.Version!, c.ObservedUtc))
                .Distinct().ToArray();
        static IEnumerable<CardEvidence> RecordedDirectoryEvidence(UnconventionalCandidate candidate) =>
            candidate.RecordedDirectory == null ? [] :
                [new(candidate.SourcePath, candidate.ObservedUtc, "Recorded install directory: " + candidate.RecordedDirectory)];

        // Keep executable-specific evidence associated with its path until a copy is projected.
        // The remaining folder evidence is contextual and can be shared by sibling copies.
        var executableEvidence = catalog == null ? null : new Dictionary<CardEvidence, string>(ReferenceEqualityComparer.Instance);
        var retainedObservations = catalog == null ? null : new HashSet<string>(Paths);
        foreach (var r in recognition)
        {
            if (retainedObservations != null && (r.Stale || r.Incomplete || r.Reasons.Contains("PeOriginalFilenameConflict") ||
                r.Reasons.Contains("ExtensionLaunchConflict") || r.Reasons.Contains("PackageManifestSet") ||
                r.Reasons.Contains("TechnicalContext") || r.Reasons.Contains("SupportLocation")))
                retainedObservations.Add(r.Path);
            var evidence = r.Reasons.Select(reason => new CardEvidence("IndexedRecognition", epoch, reason)).ToList();
            foreach (var c in claims[r.Path])
            {
                evidence.Add(new(c.SourcePath, c.ObservedUtc,
                    $"{c.Kind}: {c.ProductId} / {c.Name} ({c.State}); version: {c.Version ?? "unknown"}"));
                evidence.AddRange(RecordedDirectoryEvidence(c));
                foreach (var conflict in c.Conflicts) evidence.Add(new(c.SourcePath, c.ObservedUtc, "Conflict: " + conflict));
            }
            if (modules != null)
            {
                var report = modules.InspectFolder(new(r.Path, files[r.Path].Where(e => Current(e.Path))
                    .Select(e => Path.GetFileName(e.Path)).ToArray()), null);
                if (report.PackConflicts.Any()) retainedObservations?.Add(r.Path);
                foreach (var candidate in report.Candidates)
                    evidence.Add(new(candidate.Detector, epoch, $"Role hypothesis: {candidate.Role}; {string.Join(", ", candidate.Reasons)}"));
            }
            foreach (var exe in r.Executables)
            {
                void AddExecutableEvidence(CardEvidence item)
                {
                    evidence.Add(item);
                    if (executableEvidence != null) executableEvidence[item] = exe.Path;
                }
                if (lookup.CurrentPe(exe.Path) is { } pe)
                    AddExecutableEvidence(new("PE: " + exe.Path, epoch,
                        $"Product: {pe.Product}; company: {pe.Company}; version: {pe.ProductVersion ?? pe.FileVersion}"));
                foreach (var shortcut in lookup.CurrentShortcuts(exe.Path))
                    AddExecutableEvidence(new("Shortcut: " + shortcut, epoch, "References " + exe.Path));
            }
            var instance = new IndexedCardInstance("observation:" + r.Path, r.Path, r.Classification.ToString(),
                r.MainExecutable, r.Executables, evidence.ToArray())
            {
                SourceVersions = Versions(claims[r.Path]),
                ArtifactKinds = r.Reasons.Contains("PackageManifestSet") ? [DiscoveredArtifactKind.WindowsPackage] : []
            };
            var kind = r.Classification == IndexedRecognitionKind.Component ? "Component" :
                r.Classification == IndexedRecognitionKind.Unresolved ? "Unresolved" : "ApplicationCandidate";
            cards.Add(new(instance.Key, Path.GetFileName(r.Path), kind, [instance], []));
        }

        var attachedPackages = new HashSet<IndexedPackageRecord>();
        var packageClaims = (packages ?? []).Where(p => p != null && !string.IsNullOrWhiteSpace(p.Identity)
            && !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Source)
            && !string.IsNullOrWhiteSpace(p.InstallDirectory) && p.ObservedUtc == epoch)
            .Select(p => (Package: p, Resolved: scopes.TryResolveObservation(p.InstallDirectory!, p.ObservedUtc, Blocked, out var resolved)
                ? resolved : null))
            .Where(x => x.Resolved != null && Current(x.Resolved) && entries[x.Resolved].IsDirectory &&
                scopes.ObservationCurrent(x.Package.InstallDirectory!, x.Resolved, entries[x.Resolved].LastSeenUtc))
            .ToLookup(x => x.Resolved!, x => x.Package, Paths);
        var conflictingPaths = external.Candidates.Where(c => c.CurrentSourceAndDirectory && c.Conflicts.Length != 0)
            .Select(c => c.Directory).ToHashSet(Paths);
        CardVersionEvidence[] PackageVersions(string path) => packageClaims[path]
            .Where(p => UnconventionalEvidence.VersionEvidence(p.Version) != null)
            .Select(p => new CardVersionEvidence(p.Source, p.Identity, p.Version!, p.ObservedUtc)).Distinct().ToArray();
        var manifestConflictCache = new Dictionary<string, CardEvidence[]>(Paths);
        CardEvidence[] ManifestPackageConflicts(string path)
        {
            if (manifestConflictCache.TryGetValue(path, out var cached)) return cached;
            var windowsPackages = packageClaims[path].Where(p => Paths.Equals(p.Source, "WindowsPackageManager")).ToArray();
            var names = windowsPackages.ToLookup(p => p.Name, Paths);
            var versionsByName = names.ToDictionary(g => g.Key, g => g
                .Where(p => UnconventionalEvidence.VersionEvidence(p.Version) != null)
                .ToLookup(p => p.Version!, StringComparer.Ordinal), Paths);
            IEnumerable<IndexedPackageRecord> Contradictions(UnconventionalCandidate manifest)
            {
                foreach (var group in names)
                    if (!Paths.Equals(group.Key, manifest.Name))
                        foreach (var package in group) yield return package;
                if (manifest.Version == null) yield break;
                if (!versionsByName.TryGetValue(manifest.Name, out var versions)) yield break;
                foreach (var group in versions)
                    if (!StringComparer.Ordinal.Equals(manifest.Version, group.Key))
                        foreach (var package in group) yield return package;
            }
            IEnumerable<CardEvidence> FindConflicts()
            {
                foreach (var manifest in claims[path].Where(c => c.CurrentSourceAndDirectory &&
                             c.Kind == UnconventionalSourceKind.ApplicationManifest))
                foreach (var package in Contradictions(manifest))
                {
                    var version = UnconventionalEvidence.VersionEvidence(package.Version);
                    yield return new(manifest.SourcePath, manifest.ObservedUtc,
                        $"Conflict: AppX identity {manifest.Name} / version: {manifest.Version ?? "unknown"} disagrees with " +
                        $"{package.Source} {package.Name} / version: {version ?? "unknown"}");
                }
            }
            var first = FindConflicts().Take(9).ToArray();
            if (first.Length > 8)
                first = [.. first.Take(8), new("Package", epoch, "Conflict: Additional AppX package conflicts omitted")];
            manifestConflictCache[path] = first;
            return first;
        }
        IndexedCardInstance AttachPackages(IndexedCardInstance instance)
        {
            var matching = packageClaims[instance.Path].ToArray();
            if (matching.Length == 0) return instance;
            var evidence = matching.SelectMany(p => (p.Evidence ?? []).Select(e =>
                new CardEvidence(p.Source, p.ObservedUtc, e)).Prepend(
                    new(p.Source, p.ObservedUtc, $"Package identity claim: {p.Identity} / {p.Name} / version: {p.Version ?? "unknown"}"))
                .Concat(!Paths.Equals(p.InstallDirectory, instance.Path)
                    ? new[] { new CardEvidence(p.Source, p.ObservedUtc, "Recorded install directory: " + p.InstallDirectory) } : [])).ToList();
            var identities = matching.Select(p => p.Identity).Distinct(Paths).ToArray();
            var names = matching.Select(p => p.Name).Distinct(Paths).ToArray();
            var versions = matching.Select(p => p.Version ?? "").Distinct(StringComparer.Ordinal).ToArray();
            var sources = matching.Select(p => p.Source).Distinct(Paths).Order(Paths).ToArray();
            bool conflict = sources.Length != 1 || identities.Length != 1 || names.Length != 1 || versions.Length != 1;
            if (conflict) evidence.Add(new("Package", epoch,
                "Conflicting package identities, names, versions or sources: " + string.Join(", ", sources)));
            var manifestConflicts = ManifestPackageConflicts(instance.Path).Distinct().ToArray();
            evidence.AddRange(manifestConflicts);
            if (conflict || manifestConflicts.Length != 0) conflictingPaths.Add(instance.Path);
            foreach (var p in matching) attachedPackages.Add(p);
            return instance with { Evidence = [.. instance.Evidence, .. evidence],
                SourceVersions = [.. instance.SourceVersions, .. PackageVersions(instance.Path)],
                Version = !conflictingPaths.Contains(instance.Path) &&
                    UnconventionalEvidence.VersionEvidence(versions[0]) != null ? versions[0] : null };
        }
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var path = card.Instances[0].Path;
            if (packageClaims.Contains(path)) card = card with { Instances = [AttachPackages(card.Instances[0])] };
            if (conflictingPaths.Contains(path)) card = card with { Kind = "Unresolved" };
            cards[i] = card;
        }

        // Source claims can group presentation only when a current, nonconflicting source
        // identifies the observed directory. Copies retain their independent keys.
        var byPath = cards.ToDictionary(c => c.Instances[0].Path, Paths);
        var groups = new Dictionary<string, List<IndexedLibraryCard>>(Paths);
        foreach (var group in external.Candidates.Where(c => c.State == UnconventionalState.Observed)
                     .GroupBy(c => c.Directory, Paths))
        {
            if (conflictingPaths.Contains(group.Key)) continue;
            var distinct = group.Select(c => (c.Kind, c.ProductId, c.Name)).Distinct().ToArray();
            if (distinct.Length != 1 || !byPath.TryGetValue(group.Key, out var card)) continue;
            var claim = distinct[0];
            var key = claim.Kind + ":" + claim.ProductId + ":" + claim.Name;
            if (!groups.TryGetValue(key, out var members)) groups[key] = members = [];
            members.Add(card with { Name = claim.Name, Kind = claim.Kind == UnconventionalSourceKind.SteamManifest
                ? "GameCandidate" : "ApplicationCandidate" });
        }
        var groupedKeys = groups.Values.SelectMany(g => g).Select(c => c.Key).ToHashSet(Paths);
        cards.RemoveAll(c => groupedKeys.Contains(c.Key));
        foreach (var group in groups)
        {
            cards.Add(new("claim:" + group.Key, group.Value[0].Name, group.Value[0].Kind,
                group.Value.SelectMany(c => c.Instances).OrderBy(i => i.Path, Paths).ToArray(), []));
        }

        foreach (var group in external.Candidates.Where(c => c.CurrentSourceAndDirectory).GroupBy(c => c.Directory, Paths))
        {
            if (byPath.ContainsKey(group.Key)) continue;
            var evidence = group.SelectMany(c => new[] { new CardEvidence(c.SourcePath, c.ObservedUtc,
                    $"{c.Kind}: {c.ProductId} / {c.Name} (directory claim; no launch evidence); version: {c.Version ?? "unknown"}") }
                .Concat(RecordedDirectoryEvidence(c))
                .Concat(c.Conflicts.Select(conflict => new CardEvidence(c.SourcePath, c.ObservedUtc, "Conflict: " + conflict))))
                .Distinct().ToArray();
            var instance = new IndexedCardInstance("observation:" + group.Key, group.Key,
                "DirectoryClaim", null, [], evidence) { SourceVersions = Versions(group) };
            var names = group.Select(c => c.Name).Distinct(Paths).ToArray();
            instance = AttachPackages(instance);
            bool conflict = conflictingPaths.Contains(group.Key) || names.Length != 1;
            cards.Add(new(instance.Key, names.Length == 1 ? names[0] : Path.GetFileName(group.Key),
                conflict ? "Unresolved" : "ApplicationCandidate", [instance], []));
        }

        // Rules and packs are hints. Index paths once so matching common folder names
        // does not require scanning all cards for each directory.
        var cardByPath = new Dictionary<string, int>(Paths);
        for (int i = 0; i < cards.Count; i++)
            foreach (var instance in cards[i].Instances)
                cardByPath[instance.Path] = i;
        var configuredRules = settings.ApplicationRules.ToLookup(r => r.Folder, Paths);
        foreach (var directory in index.Entries.Where(e => e.IsDirectory &&
                     applicationFolders.Contains(Path.GetFileName(e.Path)) && Current(e.Path)))
        {
            var name = Path.GetFileName(directory.Path);
            var freshFiles = files[directory.Path].Where(f => Current(f.Path)).ToArray();
            var ruleEvidence = new List<CardEvidence>();
            bool configured = false;
            if (modules == null)
            {
                foreach (var rule in configuredRules[name])
                {
                    if (rule.ParentFile != null && !HasParentFile(directory.Path, rule.ParentFile)) continue;
                    foreach (var file in freshFiles.Where(f =>
                                 FileSystemName.MatchesSimpleExpression(rule.File, Path.GetFileName(f.Path), ignoreCase: true)))
                    {
                        configured = true;
                        ruleEvidence.Add(new("Configured application rule: " + rule.Id, file.LastSeenUtc,
                            $"Role: {rule.Role}; owner hypothesis: {rule.Owner ?? "unknown"}; file: {file.Path}" +
                            (rule.ParentFile == null ? "" : "; Parent file: " + rule.ParentFile)));
                    }
                }
            }
            else
            {
                var report = modules.InspectFolder(new(directory.Path,
                    freshFiles.Select(f => Path.GetFileName(f.Path)).ToArray())
                    { HasParentFile = file => HasParentFile(directory.Path, file) }, null);
                foreach (var hint in report.PackHints)
                {
                    bool configuredHint = modules.IsConfiguredApplicationPack(hint.Source);
                    configured |= configuredHint;
                    ruleEvidence.Add(new(configuredHint ? "Configured application rule: " + hint.RuleId :
                        hint.Source + "/" + hint.RuleId, epoch,
                        $"Role: {hint.Role}; owner hypothesis: {hint.Owner ?? "unknown"}; {string.Join(", ", hint.Evidence)}"));
                }
                foreach (var conflict in report.PackConflicts)
                {
                    retainedObservations?.Add(directory.Path);
                    ruleEvidence.Add(new(conflict.Source + "/" + conflict.RuleId, epoch, "Conflict: " + conflict.Reason));
                }
            }
            if (ruleEvidence.Count == 0) continue;
            var evidence = ruleEvidence.Distinct().ToArray();
            if (cardByPath.TryGetValue(directory.Path, out var cardIndex))
            {
                var card = cards[cardIndex];
                cards[cardIndex] = card with { Instances = card.Instances.Select(x => Paths.Equals(x.Path, directory.Path)
                    ? x with { Evidence = [.. x.Evidence, .. evidence] } : x).ToArray() };
            }
            else
            {
                var instance = new IndexedCardInstance("observation:" + directory.Path, directory.Path,
                    "RuleHint", null, [], evidence);
                cards.Add(new(instance.Key, name, configured ? "ApplicationCandidate" : "Unresolved", [instance], []));
            }
        }
        // Catalog IDs and passports are durable identities. A matching indexed path cannot verify a hash.
        // Keep their presentation separate from current observations until an explicit identity check occurs.
        var attachedPassports = new HashSet<InstallationPassport>();
        if (catalog != null)
        {
            ProductCards.Validate(catalog.Products, catalog.Entries);
            var passportByCatalog = (passports ?? []).Where(p => Guid.TryParse(p.CatalogId, out _))
                .ToLookup(p => Guid.Parse(p.CatalogId!), p => p);
            var catalogTargets = PathIndex.CatalogTargets(index, catalog, scopes, Blocked).ToDictionary(t => t.Entry);
            var proofs = (identityProofs ?? []).Where(p => p != null && p.ObservedUtc == epoch &&
                p.Sha256 is { Length: 64 } && p.Sha256.All(Uri.IsHexDigit) &&
                !string.IsNullOrWhiteSpace(p.ExecutablePath) && Current(p.ExecutablePath) &&
                !entries[p.ExecutablePath].IsDirectory && p.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .ToLookup(p => p.ExecutablePath, Paths);
            var verifiedCopyPaths = new Dictionary<string, string>(Paths);
            var observations = cards.SelectMany(c => c.Instances.Select(i => (Card: c, Instance: i)))
                .SelectMany(x => x.Instance.Executables.Select(e => e.Path)
                    .Concat(x.Instance.MainExecutable == null ? [] : new[] { x.Instance.MainExecutable })
                    .Distinct(Paths).Select(path => (Path: path, x.Card, x.Instance)))
                .ToLookup(x => x.Path, Paths);
            IndexedCardInstance Copy(CatalogEntry e)
            {
                var matchingPassports = passportByCatalog[e.Id].ToArray();
                var ps = matchingPassports.Length == 1 && matchingPassports[0].Id == e.Id ? matchingPassports[0] : null;
                if (ps != null) attachedPassports.Add(ps);
                catalogTargets.TryGetValue(e, out var target);
                var executable = target?.Executable ?? Path.Combine(e.Path, e.Executable);
                var directory = target?.Directory ?? e.Path;
                bool verified = target != null && proofs.Contains(executable) && proofs[executable].All(p =>
                    Paths.Equals(p.Sha256, e.Sha256) && Paths.Equals(p.RecordedExecutablePath ?? p.ExecutablePath, target.Recorded));
                if (verified)
                {
                    verifiedCopyPaths[executable] = directory;
                }
                var observed = verified ? observations[executable].ToArray() : [];
                var evidence = observed.SelectMany(x => x.Card.Evidence.Concat(x.Instance.Evidence.Where(item =>
                        !executableEvidence!.TryGetValue(item, out var target) || Paths.Equals(target, executable))))
                    .Concat(verified ? external.Candidates.Where(c => c.CurrentSourceAndDirectory &&
                        Paths.Equals(c.Directory, directory)).SelectMany(c => new[] { new CardEvidence(c.SourcePath, c.ObservedUtc,
                            $"{c.Kind}: {c.ProductId} / {c.Name} (directory claim); version: {c.Version ?? "unknown"}") }
                        .Concat(RecordedDirectoryEvidence(c))
                        .Concat(c.Conflicts.Select(conflict => new CardEvidence(c.SourcePath, c.ObservedUtc, "Conflict: " + conflict)))) : [])
                    .Concat(verified ? ManifestPackageConflicts(directory) : [])
                    .Prepend(new("UserCatalog", default, "User-confirmed catalog copy", true)).Distinct().ToArray();
                if (verified && target?.AliasMount != null)
                    evidence = [.. evidence, new("UserCatalog", epoch, $"Recorded catalog executable: {target.Recorded}")];
                if (matchingPassports.Length > 0 && ps == null)
                    evidence = [.. evidence, new("Passport", default, "Conflicting passport identity records")];
                return new("catalog:" + e.Id, e.Path, verified ? "Verified" : "IdentityNotReverified",
                    verified ? executable : null, observed.SelectMany(x => x.Instance.Executables)
                        .Where(x => Paths.Equals(x.Path, executable))
                        .DistinctBy(x => x.Path, Paths).ToArray(),
                    evidence)
                {
                    CatalogId = e.Id, PassportId = ps?.Id, Passport = ps, Version = e.UserVersion,
                    SourceVersions = verified
                        ? [.. Versions(external.Candidates.Where(c => Paths.Equals(c.Directory, directory))), .. PackageVersions(directory)]
                        : []
                };
            }
            var grouped = catalog.Entries.Where(e => e.ProductId.HasValue).ToLookup(e => e.ProductId!.Value);
            foreach (var product in catalog.Products.OrderBy(p => p.Name, Paths).ThenBy(p => p.Id))
                cards.Add(new("product:" + product.Id, product.Name, product.Kind.ToString(),
                    grouped[product.Id].OrderBy(e => e.Path, Paths).ThenBy(e => e.Id).Select(Copy).ToArray(),
                    [new("UserCatalog", default, "User-confirmed product group", true)]));
            foreach (var e in catalog.Entries.Where(e => e.ProductId == null))
                cards.Add(new("catalog:" + e.Id, e.DisplayName ?? e.DetectedName, "CatalogCopy", [Copy(e)], []));
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                var card = cards[i];
                if (card.Key.StartsWith("product:", StringComparison.Ordinal) ||
                    card.Key.StartsWith("catalog:", StringComparison.Ordinal)) continue;
                // Suppress only a lossless, single-target observation. A folder may contain
                // other products or releases even when recognition chose a main executable.
                bool Replaced(IndexedCardInstance instance)
                {
                    if (instance.State is not (nameof(IndexedRecognitionKind.ProductCandidate) or
                        nameof(IndexedRecognitionKind.PossibleProduct))) return false;
                    if (retainedObservations!.Contains(instance.Path) || instance.Executables.Length != 1 || instance.SourceVersions.Length != 0 ||
                        claims.Contains(instance.Path) || packageClaims.Contains(instance.Path) ||
                        conflictingPaths.Contains(instance.Path)) return false;
                    if (instance.Executables[0].Role is not (ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct))
                        return false;
                    if (instance.MainExecutable == null && DiscoverySignals.IsVersion(Path.GetFileName(instance.Path), settings))
                        return false;
                    var target = instance.Executables[0].Path;
                    if (!verifiedCopyPaths.TryGetValue(target, out var copyPath) ||
                        !Paths.Equals(Path.GetDirectoryName(target), instance.Path)) return false;
                    if (instance.MainExecutable == null && DiscoverySignals.IsVersion(Path.GetFileName(copyPath), settings))
                        return false;
                    bool SameCopyDirectory()
                    {
                        if (!Current(copyPath) || !entries[copyPath].IsDirectory) return false;
                        if (Paths.Equals(instance.Path, copyPath)) return true;
                        if (index.Roots.Contains(instance.Path, Paths)) return false;
                        string? binary = instance.Path;
                        if (DiscoverySignals.IsArchitecture(Path.GetFileName(binary), settings))
                        {
                            if (index.Roots.Contains(binary, Paths)) return false;
                            binary = Path.GetDirectoryName(binary);
                            if (binary == null) return false;
                        }
                        return Paths.Equals(Path.GetDirectoryName(binary), copyPath) &&
                            settings.Recognition.BinaryDirectories.Contains(Path.GetFileName(binary)) &&
                            !index.Roots.Contains(binary, Paths) && Current(binary) && entries[binary].IsDirectory &&
                            Current(instance.Path) && entries[instance.Path].IsDirectory;
                    }
                    return SameCopyDirectory() &&
                        (instance.MainExecutable == null || Paths.Equals(instance.MainExecutable, target));
                }
                var remaining = card.Instances.Where(instance => !Replaced(instance)).ToArray();
                if (remaining.Length == 0) cards.RemoveAt(i);
                else if (remaining.Length != card.Instances.Length) cards[i] = card with { Instances = remaining };
            }
        }
        foreach (var p in (passports ?? []).Where(p => !attachedPassports.Contains(p)))
        {
            var last = p.Observations.LastOrDefault();
            if (last == null) continue;
            var instance = new IndexedCardInstance("passport:" + p.Id, last.Path, "Historical", null, [], [])
                { PassportId = p.Id, Passport = p, Version = last.Version };
            cards.Add(new(instance.Key, p.Name, "Passport", [instance], []));
        }

        var standalone = new List<IndexedPackageRecord>();
        foreach (var package in (packages ?? []).Where(p => !attachedPackages.Contains(p)))
        {
            if (package == null || string.IsNullOrWhiteSpace(package.Identity) || string.IsNullOrWhiteSpace(package.Name) ||
                string.IsNullOrWhiteSpace(package.Source) || package.ObservedUtc == default)
            { rejected.Add("InvalidPackage"); continue; }
            standalone.Add(package);
        }
        static string PackageKey(IndexedPackageRecord p) => "package:" + p.Source + ":" + p.Identity;
        var packageGroups = standalone.GroupBy(PackageKey, Paths).ToArray();
        var reservedKeys = packageGroups.Select(g => g.Key).ToHashSet(Paths);
        foreach (var group in packageGroups.OrderBy(g => g.Key, Paths).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var groupCount = group.Count();
            static string Digest<T>(T value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value)));
            var keyed = group.Select(p => (Package: p, Digest: groupCount == 1 ? "" :
                Digest(new { p.Source, p.Identity, p.InstallDirectory, p.Name, p.Version })))
                .OrderBy(x => x.Digest, StringComparer.Ordinal)
                .ThenBy(x => x.Package.ObservedUtc)
                .ThenBy(x => groupCount == 1 ? "" : Digest(x.Package.Evidence), StringComparer.Ordinal).ToArray();
            var baseKey = group.Select(PackageKey).Order(StringComparer.Ordinal).First();
            var suffixes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (package, digest) in keyed)
            {
                var key = baseKey;
                if (keyed.Length > 1)
                {
                    var prefix = baseKey + ":" + digest;
                    suffixes.TryGetValue(prefix, out var suffix);
                    do { key = prefix + ":" + ++suffix; } while (!reservedKeys.Add(key));
                    suffixes[prefix] = suffix;
                }
                var evidence = (package.Evidence ?? []).Select(e => new CardEvidence(package.Source, package.ObservedUtc, e))
                    .Prepend(new(package.Source, package.ObservedUtc,
                        $"Package identity claim: {package.Identity} / {package.Name} / version: {package.Version ?? "unknown"}")).ToArray();
                var instance = new IndexedCardInstance(key,
                    package.InstallDirectory ?? "", "SourceClaim", null, [], evidence) { Version = package.Version };
                cards.Add(new(instance.Key, package.Name, "Package", [instance], evidence));
            }
        }

        var artifactSettings = settings.Artifacts;
        var archiveTypes = artifactSettings.PackageExtensions
            .ToDictionary(ext => ext, _ => DiscoveredArtifactKind.PackageArchive, Paths);
        foreach (var ext in artifactSettings.NugetExtensions) archiveTypes.Add(ext, DiscoveredArtifactKind.NuGetPackage);
        var archives = archiveTypes.GetAlternateLookup<ReadOnlySpan<char>>();
        var pluginExtensions = artifactSettings.PluginExtensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var artifactRules = settings.ArtifactRules.Where(r => r.Folder != null).ToLookup(r => r.Folder!, Paths);
        var globalRules = settings.ArtifactRules.Where(r => r.Folder == null).ToArray();
        bool artifactsEnabled = modules == null || modules.Inspect(ModuleRegistry.ArtifactModule)?.Enabled == true;
        // Keep only manifest candidates and their direct supporting files. Most indexed
        // files belong to unrelated directories, so do not index their names again.
        var extensionEvidence = new Dictionary<string, (IndexEntry Manifest, IndexEntry? Support)>(Paths);
        if (artifactsEnabled)
        {
            foreach (var e in index.Entries)
            {
                if (e.IsDirectory || !Path.GetFileName(e.Path.AsSpan()).Equals(
                        artifactSettings.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    continue;
                var parent = Path.GetDirectoryName(e.Path);
                if (parent != null && Current(parent) && entries[parent].IsDirectory && Current(e.Path))
                    extensionEvidence[parent] = (e, null);
            }
            if (extensionEvidence.Count != 0)
            {
                foreach (var e in index.Entries)
                {
                    if (e.IsDirectory) continue;
                    var name = Path.GetFileName(e.Path.AsSpan());
                    bool content = name.Equals(artifactSettings.ExtensionContentTypes.AsSpan(), StringComparison.OrdinalIgnoreCase);
                    if (!content && !Path.GetExtension(name).Equals(
                            artifactSettings.AssemblyExtension.AsSpan(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Equals(artifactSettings.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase)) continue;
                    var parent = Path.GetDirectoryName(e.Path);
                    if (parent == null || !extensionEvidence.TryGetValue(parent, out var candidate) || !Current(e.Path))
                        continue;
                    var previous = candidate.Support;
                    if (previous != null)
                    {
                        var previousName = Path.GetFileName(previous.Path.AsSpan());
                        bool previousContent = previousName.Equals(artifactSettings.ExtensionContentTypes.AsSpan(), StringComparison.OrdinalIgnoreCase);
                        int order = name.CompareTo(previousName, StringComparison.OrdinalIgnoreCase);
                        if ((!content && previousContent) || (content == previousContent &&
                            (order > 0 || (order == 0 && name.CompareTo(previousName, StringComparison.Ordinal) >= 0))))
                            continue;
                    }
                    extensionEvidence[parent] = (candidate.Manifest, e);
                }
            }
        }
        foreach (var e in index.Entries.Where(e => artifactsEnabled))
        {
            var ext = Path.GetExtension(e.Path.AsSpan());
            bool archive = archives.TryGetValue(ext, out var archiveKind) && !e.IsDirectory;
            bool pluginSuffix = pluginExtensions.Contains(ext);
            bool extension = extensionEvidence.TryGetValue(e.Path, out var support) && e.IsDirectory && support.Support != null;
            if (!archive && !pluginSuffix && !extension && settings.ArtifactRules.IsEmpty) continue;
            var parent = Path.GetDirectoryName(e.Path);
            var name = Path.GetFileName(e.Path);
            var folderRules = parent == null ? Enumerable.Empty<ArtifactRuleSettings>() : artifactRules[Path.GetFileName(parent)];
            var rules = globalRules.Length == 0 && !folderRules.Any()
                ? Array.Empty<ArtifactRuleSettings>() : folderRules.Concat(globalRules)
                    .Where(r => FileSystemName.MatchesSimpleExpression(r.File, name, ignoreCase: true)).ToArray();
            bool plugin = pluginSuffix && parent != null &&
                settings.Folders.Plugin.Contains(Path.GetFileName(parent));
            if (!archive && !plugin && !extension && rules.Length == 0) continue;
            var evidence = new List<CardEvidence> { new("Index", e.LastSeenUtc, "Filename: " + name) };
            if (archive || plugin) evidence.Add(new("Index", e.LastSeenUtc, $"Filename extension: {ext}"));
            foreach (var rule in rules)
                evidence.Add(new("Configured artifact rule: " + rule.Id, e.LastSeenUtc, rule.Kind.ToString()));
            if (plugin) evidence.Add(new("Index", e.LastSeenUtc, "Plugin directory context"));
            if (extension)
            {
                evidence.Add(new("Index", support.Manifest.LastSeenUtc, "Extension manifest: " + Path.GetFileName(support.Manifest.Path)));
                evidence.Add(new("Index", support.Support!.LastSeenUtc, "Extension support: " + Path.GetFileName(support.Support.Path)));
            }
            var kinds = new HashSet<DiscoveredArtifactKind>();
            if (archive) kinds.Add(archiveKind);
            if (plugin) kinds.Add(DiscoveredArtifactKind.Plugin);
            if (extension) kinds.Add(DiscoveredArtifactKind.Extension);
            foreach (var rule in rules) kinds.Add(rule.Kind);
            var instance = new IndexedCardInstance("artifact:" + e.Path, e.Path,
                Current(e.Path) ? "FilenameHint" : "StaleOrIncomplete", null, [],
                evidence.ToArray()) { ArtifactKinds = kinds.Order().ToArray() };
            cards.Add(new(instance.Key, Path.GetFileName(e.Path), "Artifact", [instance], []));
        }
        var ordered = cards.OrderBy(c => c.Name, Paths).ThenBy(c => c.Key, Paths).ThenBy(c => c.Key, StringComparer.Ordinal).ToArray();
        int Count(string kind) => ordered.Count(c => c.Kind == kind);
        var stats = new IndexedCardStatistics(ordered.Length, ordered.Sum(c => c.Instances.Length),
            Count("Application") + Count("SystemComponent") + Count("Runtime"), Count("ApplicationCandidate") + Count("GameCandidate"),
            Count("Package"), Count("Artifact"), Count("Component"), Count("Unresolved"));
        return new(ordered, stats, rejected.ToArray());
    }
}

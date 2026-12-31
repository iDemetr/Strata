using System.Text.Json;
using CORE.Helpers;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Modules;

namespace CORE.History;

/// <summary>Missing means absent from this scan. It does not prove uninstallation.</summary>
public sealed record CollectionDelta(
    bool IsBaseline,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Unchanged,
    int SnapshotCount)
{
    public IReadOnlyList<InstallationObservation> Installations { get; init; } = [];
    public IReadOnlyList<IdentityChange> IdentityChanges { get; init; } = [];
    public IReadOnlyList<string> UnresolvedPaths { get; init; } = [];
}

public sealed record ExecutableEvidence(string Name, long Length, long LastWriteUtcTicks);
public sealed record DiscoveryEvidenceObservation(string Path, DiscoveryDisposition Disposition,
    DiscoveryUncertainty Uncertainty, ProductHypothesis[] Hypotheses);
public sealed record InstallationObservation(
    string Id, string ProductName, string ProductType, string[] Paths, ExecutableEvidence[] Executables)
{
    public string? PhysicalPath { get; init; }
    public string? MainExecutable { get; init; }
    public string? ObservedVersion { get; init; }
    public PassportComponent[] Components { get; init; } = [];
    public bool PassportIdentityAmbiguous { get; init; }
    public string? CatalogId { get; init; }
    public string? SelectedSha256 { get; init; }
    public CatalogFolder[] Folders { get; init; } = [];
    public string[] RegisteredEntryPoints { get; init; } = [];
    public string[] Exclusions { get; init; } = [];
}
public sealed record IdentityChange(string Kind, string[] PreviousPaths, string[] CurrentPaths);

public sealed record OwnerObservation(OwnerHint Owner, DateTimeOffset LastSeenUtc, bool InLatestSnapshot);
public sealed record FolderTrace(FolderReport Folder, DateTimeOffset SnapshotUtc, OwnerObservation[] Observations);

public static partial class CollectionHistory
{
    private const int FormatVersion = 1;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    internal sealed record Snapshot(DateTimeOffset CapturedAtUtc, string[] Products,
        InstallationObservation[]? Installations = null,
        InstallationObservation[]? UnresolvedInstallations = null, string[]? UnresolvedPaths = null)
    {
        public IdentityChange[] IdentityChanges { get; init; } = [];
        public DiscoveryEvidenceObservation[] DiscoveryEvidence { get; init; } = [];
    }
    internal sealed partial record HistoryFile(int Version, string Root, List<Snapshot> Snapshots, string[]? Roots = null)
    {
        public string? CatalogPath { get; init; }
        public List<ExternalUninstallEvidence> Uninstalls { get; init; } = [];
    }

    /// <summary>The first successful scan reports every discovered path as added.</summary>
    public static CollectionDelta Update(string root, string historyPath, string? catalogPath = null,
        ModuleRegistry? modules = null) =>
        UpdateCore([root], historyPath, false, catalogPath, modules: modules);

    /// <summary>Explicitly compares a fixed set of collection roots as one transaction.</summary>
    public static CollectionDelta UpdateRoots(IEnumerable<string> roots, string historyPath, string? catalogPath = null,
        ModuleRegistry? modules = null) =>
        UpdateCore(roots, historyPath, true, catalogPath, modules: modules);

    internal static CollectionDelta UpdateRootsForTest(IEnumerable<string> roots, string historyPath,
        Func<string[], (InstallationObservation[] Products, HashSet<string> Unresolved)> observe) =>
        UpdateCore(roots, historyPath, true, null, observe);

    private static Stream AcquireWriterLock(string historyPath) =>
        AcquireWriterLock(() => new FileStream(historyPath + ".lock", FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose));

    // Windows can briefly deny recreation while deletion of the previous lock is pending.
    // Retry only acquisition. Never remove an existing lock or replay a history mutation.
    internal static Stream AcquireWriterLock(Func<Stream> create)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return create(); }
            catch (UnauthorizedAccessException) when (attempt < 3)
            {
                Thread.Sleep(10 << attempt);
            }
        }
    }

    private static CollectionDelta UpdateCore(IEnumerable<string> roots, string historyPath, bool multiRoot, string? catalogPath,
        Func<string[], (InstallationObservation[] Products, HashSet<string> Unresolved)>? observe = null,
        ModuleRegistry? modules = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        var selected = roots.Select(NormalizeRoot).Distinct(Paths).Order(Paths).ToArray();
        if (selected.Length == 0)
            throw new ArgumentException("Укажите хотя бы одну коллекцию.", nameof(roots));
        historyPath = Path.GetFullPath(historyPath);
        var discoveryEvidence = new List<DiscoveryEvidenceObservation>();
        if (observe == null)
        {
            var discover = (modules ?? ModuleRegistry.CreateBundled()).HistoryDiscovery();
            observe = paths => Observe(paths, discoveryEvidence, discover);
        }

        // A failed root invalidates the entire observation. Never recreate a missing collection.
        foreach (var root in selected)
            if (!File.GetAttributes(root).HasFlag(FileAttributes.Directory))
                throw new DirectoryNotFoundException($"Ожидалась папка коллекции «{root}».");

        var parent = Path.GetDirectoryName(historyPath)
            ?? throw new ArgumentException("Укажите файл истории.", nameof(historyPath));
        Directory.CreateDirectory(parent);
        using var writerLock = AcquireWriterLock(historyPath);

        var history = Read(historyPath, selected, multiRoot);
        catalogPath = catalogPath == null ? null : Path.GetFullPath(catalogPath);
        if (history.CatalogPath != null && !Paths.Equals(history.CatalogPath, catalogPath))
            throw new InvalidOperationException("Use the same catalog for subsequent snapshots.");
        var previous = history.Snapshots.LastOrDefault();
        var (observations, unresolvedPaths) = observe(selected);
        var previousKnown = (previous?.Installations ?? []).Concat(previous?.UnresolvedInstallations ?? []).ToArray();
        var changes = new List<IdentityChange>();
        var catalog = catalogPath == null ? [] : CatalogStore.Read(catalogPath)
            .Where(e => selected.Any(root => Paths.Equals(root, e.Path) || IsWithin(root, e.Path))).Where(e =>
            {
                var status = CatalogStore.Check(e);
                if (status == CatalogStatus.Unavailable)
                    throw new IOException("Catalog executable could not be verified.");
                return status == CatalogStatus.Available;
            }).ToArray();
        // An explicitly registered copy can be absent from automatic discovery.
        // Only a verified executable inside the selected roots may add an observation.
        var discovered = observations;
        var catalogPaths = catalog.Select(e => e.Path).ToHashSet(Paths);
        observations = observations.Where(i => i.PhysicalPath == null || !catalogPaths.Contains(i.PhysicalPath)).ToArray();
        foreach (var entry in catalog)
            unresolvedPaths.Remove(entry.Path);
        var unresolved = previousKnown.Select(i =>
        {
            var paths = i.Paths.Where(unresolvedPaths.Contains).ToArray();
            return i with { Paths = paths, PhysicalPath = i.PhysicalPath != null && paths.Contains(i.PhysicalPath, Paths) ? i.PhysicalPath : null };
        }).Where(i => i.Paths.Length > 0).ToArray();
        var tentative = AssignIdentities(previousKnown.Where(i => i.CatalogId == null).ToArray(),
            observations, changes, unresolvedPaths);
        var catalogById = catalog.ToDictionary(e => e.Id.ToString("N"), Paths);
        var installations = BindCatalog(tentative, catalog, previousKnown, changes, discovered).Select(i =>
            i.CatalogId != null ? CaptureCatalogExecutable(i, catalogById[i.CatalogId]) : i).ToArray();
        var confirmedIds = installations.Select(i => i.CatalogId).OfType<string>().ToHashSet(Paths);
        unresolved = unresolved.Where(i => !confirmedIds.Contains(i.Id)).ToArray();
        var current = installations.SelectMany(i => i.Paths).Distinct(Paths).Order(Paths).ToArray();

        var previousPaths = previousKnown.SelectMany(i => i.Paths).Union(previous?.Products ?? [], Paths)
            .Union(previous?.UnresolvedPaths ?? [], Paths).ToArray();
        var pending = previousPaths.Where(unresolvedPaths.Contains).Order(Paths).ToArray();
        history.Snapshots.Add(new Snapshot(DateTimeOffset.UtcNow, current, installations, unresolved, pending)
        {
            IdentityChanges = changes.ToArray(), DiscoveryEvidence = discoveryEvidence.ToArray()
        });
        history = history with { CatalogPath = catalogPath };
        history = ApplyPassports(history);
        Save(historyPath, history);

        return new CollectionDelta(history.Snapshots.Count == 1,
            current.Except(previousPaths, Paths).ToArray(),
            previousPaths.Except(current.Concat(pending), Paths).ToArray(),
            current.Intersect(previousPaths, Paths).ToArray(),
            history.Snapshots.Count)
        {
            Installations = installations,
            IdentityChanges = changes,
            UnresolvedPaths = pending
        };
    }

    private static string NormalizeRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    private static InstallationObservation CaptureCatalogExecutable(InstallationObservation observation, CatalogEntry entry)
    {
        // The catalog entry was hash-checked in this transaction. Record only its
        // selected executable here, even when discovery found a different candidate.
        var path = Path.Combine(entry.Path, entry.Executable);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        if (!Paths.Equals(hash, entry.Sha256))
            throw new IOException("The selected catalog executable changed during observation.");
        var file = new FileInfo(path);
        var evidence = new ExecutableEvidence(file.Name, stream.Length, file.LastWriteTimeUtc.Ticks);
        return observation with
        {
            MainExecutable = path,
            SelectedSha256 = hash,
            Executables = [evidence],
            RegisteredEntryPoints = CatalogStore.AllTargets(entry).Select(t => Path.Combine(entry.Path, t.Executable)).ToArray(),
            ObservedVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion
        };
    }

    private static (InstallationObservation[] Products, HashSet<string> Unresolved) Observe(string[] roots,
        List<DiscoveryEvidenceObservation> evidence, Func<string, DiscoveryResult> discover)
    {
        var products = new Dictionary<string, InstallationObservation>(Paths);
        var redirects = new List<(string Alias, string Target)>();
        var unresolved = new HashSet<string>(Paths);
        foreach (var root in roots)
        {
            var discovery = discover(root);
            evidence.AddRange(discovery.Entries.Select(e =>
                new DiscoveryEvidenceObservation(e.Path, e.Disposition, e.Uncertainty, e.ProductHypotheses)));
            foreach (var entry in discovery.Entries.Where(e => e.Status == DiscoveryStatus.InsufficientEvidence))
                unresolved.Add(entry.Path);
            foreach (var entry in discovery.Entries.Where(e => e.Status != DiscoveryStatus.InsufficientEvidence))
            {
                // A missing unique launch target cannot establish an identity signature.
                var executablePaths = new List<string>();
                if (!entry.Ambiguous && entry.MainExecutable != null)
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = false,
                        AttributesToSkip = FileAttributes.ReparsePoint,
                        IgnoreInaccessible = false
                    };
                    executablePaths.AddRange(new DirectoryInfo(entry.Path).EnumerateFiles("*", options)
                        .Where(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)).Select(f => f.FullName));
                    executablePaths.Add(entry.MainExecutable);
                    executablePaths.AddRange(entry.Components.Select(c => c.Path));
                }
                var files = executablePaths.Distinct(Paths).Select(path => new FileInfo(path))
                    .OrderBy(f => f.Name, Paths)
                    .Select(f => new ExecutableEvidence(f.Name, f.Length, f.LastWriteTimeUtc.Ticks)).ToArray();
                products[entry.Path] = new("", entry.Name, entry.Type.ToString(), [entry.Path], files)
                {
                    PhysicalPath = entry.Path,
                    MainExecutable = entry.MainExecutable,
                    PassportIdentityAmbiguous = entry.Ambiguous || entry.Uncertainty != DiscoveryUncertainty.None,
                    ObservedVersion = entry.MainExecutable == null ? null :
                        System.Diagnostics.FileVersionInfo.GetVersionInfo(entry.MainExecutable).FileVersion,
                    Components = entry.Components.Select(c => new PassportComponent(c.Path, c.Kind.ToString(), c.Evidence)).ToArray()
                };
            }
            // Only resolve immediate redirects to products already observed in selected roots.
            foreach (var folder in new DirectoryInfo(root).EnumerateDirectories())
            {
                if (!folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;
                var target = folder.ResolveLinkTarget(returnFinalTarget: true);
                if (target is DirectoryInfo)
                    redirects.Add((folder.FullName, NormalizeRoot(target.FullName)));
            }
        }

        foreach (var (alias, target) in redirects)
        {
            if (unresolved.Contains(target)) unresolved.Add(alias);
            if (products.TryGetValue(target, out var product))
                products[target] = product with { Paths = product.Paths.Append(alias).Distinct(Paths).Order(Paths).ToArray() };
        }
        return (products.Values.OrderBy(p => p.Paths[0], Paths).ToArray(), unresolved);
    }

    private static InstallationObservation[] AssignIdentities(
        InstallationObservation[] previous, InstallationObservation[] current, List<IdentityChange> changes,
        HashSet<string> unresolvedPaths)
    {
        // Compare metadata only. Equal signatures are candidates, never proof of identity.
        static string? Signature(InstallationObservation item) => item.Executables.Length == 0 ? null :
            JsonSerializer.Serialize(new
            {
                item.ProductType,
                Files = item.Executables.Select(e => new
                {
                    Name = e.Name.ToUpperInvariant(), e.Length, e.LastWriteUtcTicks
                }).OrderBy(e => e.Name, StringComparer.Ordinal).ToArray()
            });

        var oldBySignature = previous.Select(p => (Item: p, Signature: Signature(p)))
            .Where(p => p.Signature != null).GroupBy(p => p.Signature!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(p => p.Item.Paths).ToArray(), StringComparer.Ordinal);
        var newSignatures = current.Select(Signature).ToArray();
        var newCounts = newSignatures.Where(s => s != null)
            .GroupBy(s => s!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var oldByPath = previous.SelectMany(p => p.Paths.Select(path => (Path: path, Item: p)))
            .ToLookup(p => p.Path, p => p.Item, Paths);
        var oldSignatures = previous.ToDictionary(p => p.Id, Signature);
        var oldItemsBySignature = previous.Select(p => (Item: p, Signature: Signature(p)))
            .Where(p => p.Signature != null).GroupBy(p => p.Signature!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Item).ToArray(), StringComparer.Ordinal);
        var result = new InstallationObservation[current.Length];
        for (int i = 0; i < current.Length; i++)
        {
            var item = current[i];
            var signature = newSignatures[i];
            var matches = signature != null && oldItemsBySignature.TryGetValue(signature, out var found)
                ? found.Where(p => !p.Paths.Any(unresolvedPaths.Contains) || p.Paths.Intersect(item.Paths, Paths).Any()).ToArray()
                : [];
            string id = Guid.NewGuid().ToString("N");
            if (matches.Length == 1 && newCounts[signature!] == 1)
            {
                var old = matches[0];
                id = old.Id;
                // Adding or removing a junction changes aliases without moving the physical directory.
                if (old.PhysicalPath != null && item.PhysicalPath != null &&
                    !Paths.Equals(old.PhysicalPath, item.PhysicalPath))
                    changes.Add(new("PossibleMoveOrRename", old.Paths, item.Paths));
            }
            else if (matches.Length > 0)
                changes.Add(new("AmbiguousIdentity", oldBySignature[signature!], item.Paths));

            foreach (var old in item.Paths.SelectMany(path => oldByPath[path]).DistinctBy(p => p.Id))
                if (signature == null || oldSignatures[old.Id] == null)
                    changes.Add(new("AmbiguousIdentity", old.Paths, item.Paths));
                else if (oldSignatures[old.Id] != signature)
                    changes.Add(new("PossibleReplacement", old.Paths, item.Paths));
            result[i] = item with { Id = id, PassportIdentityAmbiguous = item.PassportIdentityAmbiguous ||
                signature == null || newCounts[signature] > 1 || matches.Length > 1 };
        }
        return result;
    }

    // History is evidence about names, never an instruction to access a stored path.
    public static FolderTrace Trace(string directory, string historyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        var history = Read(Path.GetFullPath(historyPath), null, false);
        var latest = history.Snapshots[^1];
        var lastSeen = new Dictionary<string, Snapshot>(Paths);
        var records = new Dictionary<string, InstallationObservation>(Paths);
        foreach (var snapshot in history.Snapshots)
        {
            if (snapshot.Installations == null)
            {
                foreach (var key in snapshot.Products) lastSeen[key] = snapshot;
                continue;
            }
            foreach (var item in snapshot.Installations)
                foreach (var key in item.CatalogId == null ? item.Paths : new[] { item.CatalogId })
                {
                    lastSeen[key] = snapshot;
                    records[key] = item;
                }
        }

        var current = new AppLibrary();
        var former = new AppLibrary();
        foreach (var (key, snapshot) in lastSeen)
        {
            var library = ReferenceEquals(snapshot, latest) ? current : former;
            records.TryGetValue(key, out var item);
            library.Append(key, new Product(item?.CatalogId != null ? item.ProductName : Path.GetFileName(key),
                TypeEntity.Application, key));
            if (item?.CatalogId != null && item.PhysicalPath != null)
                library.AddBindings(item.CatalogId, item.ProductName, item.PhysicalPath, item.Folders, item.Exclusions);
        }

        var report = FolderInspector.Inspect(directory, current);
        var observations = report.Owners
            .Concat(FolderInspector.FindOwners(report.Path, former))
            .Select(owner => new OwnerObservation(owner, lastSeen[owner.Key].CapturedAtUtc,
                ReferenceEquals(lastSeen[owner.Key], latest)))
            .ToArray();
        return new(report, latest.CapturedAtUtc, observations);
    }

    private static HistoryFile Read(string path, string[]? roots, bool multiRoot)
    {
        HistoryFile? history;
        try
        {
            using var input = File.OpenRead(path);
            history = JsonSerializer.Deserialize<HistoryFile>(input);
        }
        catch (FileNotFoundException) when (roots != null)
        {
            return new HistoryFile(FormatVersion, roots[0], [], multiRoot ? roots : null);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Не удалось прочитать JSON истории.", ex);
        }

        if (history is not { Version: FormatVersion, Snapshots.Count: > 0 } ||
            string.IsNullOrWhiteSpace(history.Root) || !Path.IsPathFullyQualified(history.Root))
            throw new InvalidDataException("Повреждённая или неподдерживаемая история коллекции.");

        var storedRoots = history.Roots ?? [history.Root];
        if ((history.CatalogPath != null && !Path.IsPathFullyQualified(history.CatalogPath)) ||
            history.Uninstalls == null || history.Uninstalls.Any(e => e == null ||
                string.IsNullOrWhiteSpace(e.InstallationId) || string.IsNullOrWhiteSpace(e.Source) ||
                e.OccurredUtc == default || e.AfterSnapshotCount is { } count &&
                (count < 1 || count > history.Snapshots.Count)))
            throw new InvalidDataException("Invalid history evidence.");
        if (storedRoots.Length == 0 || storedRoots.Any(r => string.IsNullOrWhiteSpace(r) || !Path.IsPathFullyQualified(r)) ||
            storedRoots.Distinct(Paths).Count() != storedRoots.Length ||
            !storedRoots.Contains(history.Root, Paths))
            throw new InvalidDataException("Некорректные корни истории.");
        if (roots != null && (!multiRoot && history.Roots != null || !storedRoots.ToHashSet(Paths).SetEquals(roots)))
            throw new InvalidOperationException("Файл истории относится к другой коллекции.");

        bool ValidPath(string p) => !string.IsNullOrWhiteSpace(p) &&
            Path.IsPathFullyQualified(p) && storedRoots.Any(root => IsWithin(root, p)) &&
            Path.GetFileName(p) is not ("" or "." or "..") && Paths.Equals(p, Path.GetFullPath(p));

        // A selected root is itself an installation only for a hash-verified
        // catalog copy. Discovery and unresolved paths still require descendants.
        bool IsCatalogRoot(InstallationObservation? item) =>
            history.CatalogPath != null && item is { CatalogId: not null, SelectedSha256: not null,
                PhysicalPath: { } path, MainExecutable: { } executable, PassportIdentityAmbiguous: false } &&
            storedRoots.Contains(path, Paths) && ValidPath(executable) && IsWithin(path, executable) &&
            item.RegisteredEntryPoints?.Contains(executable, Paths) == true;
        var knownCatalogRoots = new HashSet<string>(Paths);
        foreach (var snapshot in history.Snapshots)
        {
            var catalogRoots = (snapshot?.Installations ?? []).Where(IsCatalogRoot)
                .Select(i => i.PhysicalPath!).ToHashSet(Paths);
            if (snapshot?.Products == null || snapshot.CapturedAtUtc == default ||
                snapshot.DiscoveryEvidence == null || snapshot.DiscoveryEvidence.Any(e => e == null ||
                    !ValidPath(e.Path) || !Enum.IsDefined(e.Disposition) || !Enum.IsDefined(e.Uncertainty) ||
                    e.Hypotheses == null || e.Hypotheses.Any(h => h == null || !ValidPath(h.EntryPoint) ||
                        !Enum.IsDefined(h.Role) || h.Evidence == null || h.Evidence.Any(string.IsNullOrWhiteSpace))) ||
                snapshot.IdentityChanges == null || snapshot.IdentityChanges.Any(c => c == null ||
                    string.IsNullOrWhiteSpace(c.Kind) || c.PreviousPaths == null || c.CurrentPaths == null ||
                    c.PreviousPaths.Any(p => !ValidPath(p) && !knownCatalogRoots.Contains(p)) ||
                    c.CurrentPaths.Any(p => !ValidPath(p) && !catalogRoots.Contains(p))) ||
                snapshot.Products.Any(p => !ValidPath(p) && !catalogRoots.Contains(p)) ||
                snapshot.Products.Distinct(Paths).Count() != snapshot.Products.Length)
                throw new InvalidDataException("Некорректный снимок коллекции.");
            if (snapshot.UnresolvedPaths is { } pending && (pending.Any(p => !ValidPath(p)) ||
                pending.Distinct(Paths).Count() != pending.Length || pending.Intersect(snapshot.Products, Paths).Any()))
                throw new InvalidDataException("Invalid unresolved history paths.");
            if (snapshot.UnresolvedInstallations is { } unresolved &&
                (unresolved.Any(i => i == null || string.IsNullOrWhiteSpace(i.Id) || i.Paths == null ||
                    i.Paths.Length == 0 || i.Paths.Any(p => !ValidPath(p)) ||
                    (i.PhysicalPath != null && !i.Paths.Contains(i.PhysicalPath, Paths)) ||
                    !ValidCatalogEvidence(i) ||
                    i.Executables == null || i.Executables.Any(e => e == null || string.IsNullOrWhiteSpace(e.Name))) ||
                 unresolved.Select(i => i.Id).Distinct(Paths).Count() != unresolved.Length ||
                 unresolved.SelectMany(i => i.Paths).Any(p => !(snapshot.UnresolvedPaths ?? []).Contains(p, Paths)) ||
                 unresolved.SelectMany(i => i.Paths).Distinct(Paths).Count() != unresolved.SelectMany(i => i.Paths).Count() ||
                 unresolved.Select(i => i.Id).Intersect((snapshot.Installations ?? []).Select(i => i.Id), Paths).Any()))
                throw new InvalidDataException("Invalid unresolved history installations.");
            if (snapshot.Installations is { } installations &&
                (installations.Any(i => i == null || string.IsNullOrWhiteSpace(i.Id) ||
                    i.Paths == null || i.Paths.Length == 0 || i.Paths.Any(p => !ValidPath(p) &&
                        !(Paths.Equals(i.PhysicalPath, p) && IsCatalogRoot(i))) ||
                    (i.PhysicalPath != null && !i.Paths.Contains(i.PhysicalPath, Paths)) ||
                    !ValidCatalogEvidence(i) ||
                    i.Executables == null || i.Executables.Any(e => e == null || string.IsNullOrWhiteSpace(e.Name))) ||
                 installations.Select(i => i.Id).Distinct(Paths).Count() != installations.Length ||
                 installations.SelectMany(i => i.Paths.Select(p => (Path: p, Item: i)))
                     .GroupBy(x => x.Path, Paths).Any(g => g.Count() > 1 &&
                         (g.Count(x => x.Item.CatalogId == null) > 1 ||
                          g.Any(x => x.Item.CatalogId == null && !x.Item.PassportIdentityAmbiguous))) ||
                 !installations.SelectMany(i => i.Paths).ToHashSet(Paths).SetEquals(snapshot.Products)))
                throw new InvalidDataException("Некорректные сведения об установках.");
            knownCatalogRoots.UnionWith(catalogRoots);
        }
        ValidatePassports(history);
        ValidateRelationships(history);
        return history;
    }

    private static bool ValidCatalogEvidence(InstallationObservation item) =>
        (item.SelectedSha256 == null || item.CatalogId != null &&
            item.SelectedSha256.Length == 64 && item.SelectedSha256.All(char.IsAsciiHexDigit)) &&
        item.Exclusions != null && item.Exclusions.All(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p)) &&
        (item.CatalogId != null || item.Exclusions.Length == 0) &&
        item.RegisteredEntryPoints != null && item.RegisteredEntryPoints.All(p => !string.IsNullOrWhiteSpace(p) &&
            Path.IsPathFullyQualified(p)) &&
        (item.CatalogId != null || item.RegisteredEntryPoints.Length == 0) &&
        item.Components != null && item.Components.All(c => c != null && !string.IsNullOrWhiteSpace(c.Path) &&
            Path.IsPathFullyQualified(c.Path) && !string.IsNullOrWhiteSpace(c.Kind) && c.Evidence != null &&
            c.Evidence.All(e => !string.IsNullOrWhiteSpace(e))) &&
        item.Folders != null && item.Folders.All(f => f != null && !string.IsNullOrWhiteSpace(f.Path) &&
            Path.IsPathFullyQualified(f.Path) && Paths.Equals(f.Path, Path.GetFullPath(f.Path)) &&
            !string.IsNullOrWhiteSpace(f.Role)) &&
        (item.CatalogId == null ? item.Folders.Length == 0 :
            Guid.TryParseExact(item.CatalogId, "N", out var id) && id != Guid.Empty && Paths.Equals(item.Id, item.CatalogId));

    private static void Save(string path, HistoryFile history, bool? overwrite = null)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                JsonSerializer.Serialize(output, history);
                output.Flush(flushToDisk: true);
            }
            SnapshotCommit.Move(temp, path, overwrite ?? history.Snapshots.Count > 1);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}

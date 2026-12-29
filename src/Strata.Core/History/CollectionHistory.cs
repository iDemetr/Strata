using System.Text.Json;
using CORE.Library;
using CORE.Logic.Detectors;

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
public sealed record InstallationObservation(
    string Id, string ProductName, string ProductType, string[] Paths, ExecutableEvidence[] Executables)
{
    public string? PhysicalPath { get; init; }
}
public sealed record IdentityChange(string Kind, string[] PreviousPaths, string[] CurrentPaths);

public sealed record OwnerObservation(OwnerHint Owner, DateTimeOffset LastSeenUtc, bool InLatestSnapshot);
public sealed record FolderTrace(FolderReport Folder, DateTimeOffset SnapshotUtc, OwnerObservation[] Observations);

public static class CollectionHistory
{
    private const int FormatVersion = 1;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private sealed record Snapshot(DateTimeOffset CapturedAtUtc, string[] Products,
        InstallationObservation[]? Installations = null,
        InstallationObservation[]? UnresolvedInstallations = null, string[]? UnresolvedPaths = null);
    private sealed record HistoryFile(int Version, string Root, List<Snapshot> Snapshots, string[]? Roots = null);

    /// <summary>The first successful scan reports every discovered path as added.</summary>
    public static CollectionDelta Update(string root, string historyPath) =>
        UpdateCore([root], historyPath, false);

    /// <summary>Explicitly compares a fixed set of collection roots as one transaction.</summary>
    public static CollectionDelta UpdateRoots(IEnumerable<string> roots, string historyPath) =>
        UpdateCore(roots, historyPath, true);

    private static CollectionDelta UpdateCore(IEnumerable<string> roots, string historyPath, bool multiRoot)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        var selected = roots.Select(NormalizeRoot).Distinct(Paths).Order(Paths).ToArray();
        if (selected.Length == 0)
            throw new ArgumentException("Укажите хотя бы одну коллекцию.", nameof(roots));
        historyPath = Path.GetFullPath(historyPath);

        // A failed root invalidates the entire observation. Never recreate a missing collection.
        foreach (var root in selected)
            if (!File.GetAttributes(root).HasFlag(FileAttributes.Directory))
                throw new DirectoryNotFoundException($"Ожидалась папка коллекции «{root}».");

        var parent = Path.GetDirectoryName(historyPath)
            ?? throw new ArgumentException("Укажите файл истории.", nameof(historyPath));
        Directory.CreateDirectory(parent);
        using var writerLock = new FileStream(historyPath + ".lock", FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

        var history = Read(historyPath, selected, multiRoot);
        var previous = history.Snapshots.LastOrDefault();
        var (observations, unresolvedPaths) = Observe(selected);
        var previousKnown = (previous?.Installations ?? []).Concat(previous?.UnresolvedInstallations ?? []).ToArray();
        var unresolved = previousKnown.Select(i =>
        {
            var paths = i.Paths.Where(unresolvedPaths.Contains).ToArray();
            return i with { Paths = paths, PhysicalPath = i.PhysicalPath != null && paths.Contains(i.PhysicalPath, Paths) ? i.PhysicalPath : null };
        }).Where(i => i.Paths.Length > 0).ToArray();
        var changes = new List<IdentityChange>();
        var installations = AssignIdentities(previousKnown, observations, changes, unresolvedPaths);
        var current = installations.SelectMany(i => i.Paths).Distinct(Paths).Order(Paths).ToArray();

        var previousPaths = previousKnown.SelectMany(i => i.Paths).Union(previous?.Products ?? [], Paths)
            .Union(previous?.UnresolvedPaths ?? [], Paths).ToArray();
        var pending = previousPaths.Where(unresolvedPaths.Contains).Order(Paths).ToArray();
        history.Snapshots.Add(new Snapshot(DateTimeOffset.UtcNow, current, installations, unresolved, pending));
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

    private static (InstallationObservation[] Products, HashSet<string> Unresolved) Observe(string[] roots)
    {
        var products = new Dictionary<string, InstallationObservation>(Paths);
        var redirects = new List<(string Alias, string Target)>();
        var unresolved = new HashSet<string>(Paths);
        foreach (var root in roots)
        {
            var discovery = ApplicationDiscovery.Discover(new[] { root });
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
                products[entry.Path] = new("", entry.Name, entry.Type.ToString(), [entry.Path], files) { PhysicalPath = entry.Path };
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
            result[i] = item with { Id = id };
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
        foreach (var snapshot in history.Snapshots)
            foreach (var key in snapshot.Products)
                lastSeen[key] = snapshot;

        var current = new AppLibrary();
        var former = new AppLibrary();
        foreach (var (key, snapshot) in lastSeen)
        {
            var library = ReferenceEquals(snapshot, latest) ? current : former;
            library.Append(key, new Product(Path.GetFileName(key), TypeEntity.Application, key));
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
        if (storedRoots.Length == 0 || storedRoots.Any(r => string.IsNullOrWhiteSpace(r) || !Path.IsPathFullyQualified(r)) ||
            storedRoots.Distinct(Paths).Count() != storedRoots.Length ||
            !storedRoots.Contains(history.Root, Paths))
            throw new InvalidDataException("Некорректные корни истории.");
        if (roots != null && (!multiRoot && history.Roots != null || !storedRoots.ToHashSet(Paths).SetEquals(roots)))
            throw new InvalidOperationException("Файл истории относится к другой коллекции.");

        bool ValidPath(string p) => !string.IsNullOrWhiteSpace(p) &&
            Path.IsPathFullyQualified(p) && storedRoots.Any(root =>
            {
                var relative = Path.GetRelativePath(root, p);
                return relative != "." && relative != ".." && !Path.IsPathRooted(relative) &&
                    !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                    !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
            }) &&
            Path.GetFileName(p) is not ("" or "." or "..") && Paths.Equals(p, Path.GetFullPath(p));

        foreach (var snapshot in history.Snapshots)
        {
            if (snapshot?.Products == null || snapshot.CapturedAtUtc == default ||
                snapshot.Products.Any(p => !ValidPath(p)) ||
                snapshot.Products.Distinct(Paths).Count() != snapshot.Products.Length)
                throw new InvalidDataException("Некорректный снимок коллекции.");
            if (snapshot.UnresolvedPaths is { } pending && (pending.Any(p => !ValidPath(p)) ||
                pending.Distinct(Paths).Count() != pending.Length || pending.Intersect(snapshot.Products, Paths).Any()))
                throw new InvalidDataException("Invalid unresolved history paths.");
            if (snapshot.UnresolvedInstallations is { } unresolved &&
                (unresolved.Any(i => i == null || string.IsNullOrWhiteSpace(i.Id) || i.Paths == null ||
                    i.Paths.Length == 0 || i.Paths.Any(p => !ValidPath(p)) ||
                    (i.PhysicalPath != null && !i.Paths.Contains(i.PhysicalPath, Paths)) ||
                    i.Executables == null || i.Executables.Any(e => e == null || string.IsNullOrWhiteSpace(e.Name))) ||
                 unresolved.Select(i => i.Id).Distinct(Paths).Count() != unresolved.Length ||
                 unresolved.SelectMany(i => i.Paths).Any(p => !(snapshot.UnresolvedPaths ?? []).Contains(p, Paths)) ||
                 unresolved.SelectMany(i => i.Paths).Distinct(Paths).Count() != unresolved.SelectMany(i => i.Paths).Count() ||
                 unresolved.Select(i => i.Id).Intersect((snapshot.Installations ?? []).Select(i => i.Id), Paths).Any()))
                throw new InvalidDataException("Invalid unresolved history installations.");
            if (snapshot.Installations is { } installations &&
                (installations.Any(i => i == null || string.IsNullOrWhiteSpace(i.Id) ||
                    i.Paths == null || i.Paths.Length == 0 || i.Paths.Any(p => !ValidPath(p)) ||
                    (i.PhysicalPath != null && !i.Paths.Contains(i.PhysicalPath, Paths)) ||
                    i.Executables == null || i.Executables.Any(e => e == null || string.IsNullOrWhiteSpace(e.Name))) ||
                 installations.Select(i => i.Id).Distinct(Paths).Count() != installations.Length ||
                 installations.SelectMany(i => i.Paths).Count() != snapshot.Products.Length ||
                 !installations.SelectMany(i => i.Paths).ToHashSet(Paths).SetEquals(snapshot.Products)))
                throw new InvalidDataException("Некорректные сведения об установках.");
        }
        return history;
    }

    private static void Save(string path, HistoryFile history)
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
            File.Move(temp, path, overwrite: history.Snapshots.Count > 1);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}

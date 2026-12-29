using CORE.Library;

namespace CORE.History;

/// <summary>One explicit external report, never inferred from a missing path.</summary>
public sealed record ExternalUninstallEvidence(string InstallationId, DateTimeOffset OccurredUtc, string Source);

/// <summary>Explicit catalog association as observed in successful snapshots.</summary>
public sealed record FolderAssociation(string InstallationId, string ProductName, string? InstallationPath,
    string FolderPath, string Role, DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, bool InLatestSnapshot);
public sealed record InstallationTimeline(string Id, string? CatalogId, string Name, string LastPath,
    DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, string State, bool IdentityUncertain, bool Ambiguous);

public static partial class CollectionHistory
{
    private static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != "." && relative != ".." && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    // Entries passed here have already been checked against the selected physical path and executable.
    internal static InstallationObservation[] BindCatalog(InstallationObservation[] observations,
        CatalogEntry[] available, InstallationObservation[] previous, List<IdentityChange> changes)
    {
        var byPath = available.GroupBy(e => e.Path, Paths).ToDictionary(g => g.Key, g => g.ToArray(), Paths);
        return observations.Select(item =>
        {
            if (item.PhysicalPath == null || !byPath.TryGetValue(item.PhysicalPath, out var matches) || matches.Length != 1)
            {
                foreach (var former in previous.Where(p => p.CatalogId != null && p.Paths.Intersect(item.Paths, Paths).Any()))
                    changes.Add(new("PossibleReplacement", former.Paths, item.Paths));
                return item;
            }
            var entry = matches[0];
            var id = entry.Id.ToString("N");
            var old = previous.SingleOrDefault(p => p.CatalogId == id);
            if (item.MainExecutable == null || !Paths.Equals(item.MainExecutable, Path.Combine(entry.Path, entry.Executable)))
                item = item with { ProductName = entry.DetectedName, ProductType = "Application",
                    Executables = [], MainExecutable = Path.Combine(entry.Path, entry.Executable),
                    ObservedVersion = null, Components = [] };
            // Metadata matches cannot carry a catalog identity to another copy.
            changes.RemoveAll(c => c.CurrentPaths.Any(p => item.Paths.Contains(p, Paths)));
            if (old?.PhysicalPath != null && !Paths.Equals(old.PhysicalPath, item.PhysicalPath))
                changes.Add(new("CatalogPathChanged", old.Paths, item.Paths));
            foreach (var other in previous.Where(p => p.CatalogId != null && p.CatalogId != id &&
                         p.Paths.Intersect(item.Paths, Paths).Any()))
                changes.Add(new("PossibleReplacement", other.Paths, item.Paths));
            return item with
            {
                Id = id,
                CatalogId = id,
                PassportIdentityAmbiguous = false,
                Folders = entry.Folders.Where(f => !CatalogStore.IsExcluded(entry, f.Path)).ToArray()
            };
        }).ToArray();
    }

    /// <summary>Read explicit associations without accessing any recorded folder or program.</summary>
    public static FolderAssociation[] FolderAssociations(string folder, string historyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var path = NormalizeRoot(folder);
        var history = Read(Path.GetFullPath(historyPath), null, false);
        var latest = history.Snapshots[^1];
        var rows = history.Snapshots.SelectMany(snapshot => (snapshot.Installations ?? [])
            .Where(i => i.CatalogId != null)
            .SelectMany(i => i.Folders.Where(f => Paths.Equals(f.Path, path))
                .Select(f => new { Item = i, Folder = f, Snapshot = snapshot })));
        return rows.GroupBy(r => (Id: r.Item.CatalogId!, r.Folder.Role), new AssociationKeyComparer())
            .Select(g =>
            {
                var last = g.Last();
                return new FolderAssociation(g.Key.Id, last.Item.ProductName, last.Item.PhysicalPath,
                    last.Folder.Path, g.Key.Role, g.Min(r => r.Snapshot.CapturedAtUtc),
                    g.Max(r => r.Snapshot.CapturedAtUtc), g.Any(r => ReferenceEquals(r.Snapshot, latest)));
            }).OrderByDescending(a => a.LastSeenUtc).ToArray();
    }

    /// <summary>Summarize successful observations without probing recorded paths.</summary>
    public static InstallationTimeline[] Installations(string historyPath)
    {
        var history = Read(Path.GetFullPath(historyPath), null, false);
        var latest = history.Snapshots[^1];
        var rows = history.Snapshots.SelectMany(s => (s.Installations ?? [])
            .Select(i => new { Item = i, Snapshot = s }));
        return rows.GroupBy(r => r.Item.Id, Paths).Select(g =>
        {
            var last = g.Last();
            var id = g.Key;
            var state = (latest.Installations ?? []).Any(i => Paths.Equals(i.Id, id)) ? "Observed" :
                (latest.UnresolvedInstallations ?? []).Any(i => Paths.Equals(i.Id, id)) ? "Unresolved" :
                history.Uninstalls.Any(e => Paths.Equals(e.InstallationId, id)) ? "ConfirmedUninstall" : "NotObserved";
            var ambiguous = last.Item.PassportIdentityAmbiguous || last.Snapshot.IdentityChanges.Any(c =>
                c.Kind == "AmbiguousIdentity" && c.CurrentPaths.Intersect(last.Item.Paths, Paths).Any());
            return new InstallationTimeline(id, last.Item.CatalogId, last.Item.ProductName,
                last.Item.PhysicalPath ?? last.Item.Paths[0], g.Min(r => r.Snapshot.CapturedAtUtc),
                g.Max(r => r.Snapshot.CapturedAtUtc), state, last.Item.CatalogId == null, ambiguous);
        }).OrderByDescending(i => i.LastSeenUtc).ToArray();
    }

    private sealed class AssociationKeyComparer : IEqualityComparer<(string Id, string Role)>
    {
        public bool Equals((string Id, string Role) x, (string Id, string Role) y) =>
            Paths.Equals(x.Id, y.Id) && Paths.Equals(x.Role, y.Role);
        public int GetHashCode((string Id, string Role) value) =>
            HashCode.Combine(Paths.GetHashCode(value.Id), Paths.GetHashCode(value.Role));
    }

    /// <summary>Record an operator-confirmed external uninstall after a successful absence observation.</summary>
    public static void RecordConfirmedUninstall(string historyPath, string installationId,
        DateTimeOffset occurredUtc, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(installationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (!Guid.TryParse(installationId, out var parsed) || parsed == Guid.Empty)
            throw new ArgumentException("Provide a valid installation ID.", nameof(installationId));
        installationId = parsed.ToString("N");
        historyPath = Path.GetFullPath(historyPath);
        using var gate = new FileStream(historyPath + ".lock", FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        var history = Read(historyPath, null, false);
        var latest = history.Snapshots[^1];
        bool HasId(InstallationObservation i) => Paths.Equals(i.Id, installationId);
        if ((latest.Installations ?? []).Any(HasId) || (latest.UnresolvedInstallations ?? []).Any(HasId))
            throw new InvalidOperationException("The installation is present or unresolved in the latest snapshot.");
        var seen = history.Snapshots.Where(s => (s.Installations ?? []).Any(HasId)).ToArray();
        if (seen.Length == 0 || occurredUtc < seen.Max(s => s.CapturedAtUtc) ||
            occurredUtc > DateTimeOffset.UtcNow)
            throw new ArgumentException("Provide a known installation and an event date after its last observation.");
        if (history.Uninstalls.Any(e => Paths.Equals(e.InstallationId, installationId)))
            throw new InvalidOperationException("An external uninstall is already recorded.");
        history.Uninstalls.Add(new(installationId, occurredUtc.ToUniversalTime(), source.Trim()));
        Save(historyPath, history, overwrite: true);
    }

    public static ExternalUninstallEvidence[] UninstallEvidence(string historyPath) =>
        Read(Path.GetFullPath(historyPath), null, false).Uninstalls.ToArray();
}

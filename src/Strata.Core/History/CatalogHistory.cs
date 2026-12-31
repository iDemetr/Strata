using CORE.Library;

namespace CORE.History;

/// <summary>One explicit external report, never inferred from a missing path.</summary>
public sealed record ExternalUninstallEvidence(string InstallationId, DateTimeOffset OccurredUtc, string Source)
{
    public int? AfterSnapshotCount { get; init; }
}

/// <summary>Explicit catalog association as observed in successful snapshots.</summary>
public sealed record FolderAssociation(string InstallationId, string ProductName, string? InstallationPath,
    string FolderPath, string Role, DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, bool InLatestSnapshot);
public sealed record InstallationTimeline(string Id, string? CatalogId, string Name, string LastPath,
    DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, string State, bool IdentityUncertain, bool Ambiguous);
public sealed record ReviewObservationSnapshot(DateTimeOffset CapturedAtUtc, InstallationObservation[] Installations);

public static partial class CollectionHistory
{
    /// <summary>Return the latest saved discovery hypotheses without probing recorded paths.</summary>
    public static DiscoveryEvidenceObservation[] LatestDiscoveryEvidence(string historyPath) =>
        Read(Path.GetFullPath(historyPath), null, false).Snapshots[^1].DiscoveryEvidence;
    /// <summary>Read the latest successful observations, including tentative hypotheses, without probing paths.</summary>
    public static ReviewObservationSnapshot LatestReviewObservations(string historyPath)
    {
        var latest = Read(Path.GetFullPath(historyPath), null, false).Snapshots[^1];
        return new(latest.CapturedAtUtc, latest.Installations ?? []);
    }

    private static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != "." && relative != ".." && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    // Entries passed here have already been checked against the selected physical path and executable.
    internal static InstallationObservation[] BindCatalog(InstallationObservation[] observations,
        CatalogEntry[] available, InstallationObservation[] previous, List<IdentityChange> changes,
        InstallationObservation[]? discovered = null)
    {
        var byPath = available.GroupBy(e => e.Path, Paths).ToDictionary(g => g.Key, g => g.ToArray(), Paths);
        // A catalog read normally rejects duplicate targets. Also defend this boundary
        // against conflicting in-memory records, including overlapping folder roots.
        var conflicted = available.GroupBy(e => e.Id).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet();
        foreach (var group in available.SelectMany(e => CatalogStore.AllTargets(e)
                     .Select(t => (e.Id, Path: Path.GetFullPath(Path.Combine(e.Path, t.Executable)))))
                 .GroupBy(t => t.Path, Paths).Where(g => g.Select(t => t.Id).Distinct().Count() > 1))
            foreach (var target in group) conflicted.Add(target.Id);
        // A catalog copy may select a nested executable. Keep discovery of its
        // enclosing folder as evidence without issuing another passport for the
        // same target. Other executables in that subtree remain independent.
        var selectedTargets = available.Select(e => Path.GetFullPath(Path.Combine(e.Path, e.Executable)))
            .ToHashSet(Paths);
        var result = observations.Where(i => i.PhysicalPath == null || !byPath.ContainsKey(i.PhysicalPath))
            .Select(i => i.CatalogId == null && i.MainExecutable != null && selectedTargets.Contains(i.MainExecutable)
                ? i with { PassportIdentityAmbiguous = true } : i).ToList();
        foreach (var group in available.Where(e => conflicted.Contains(e.Id)).GroupBy(e => e.Path, Paths))
        {
            var observed = (discovered ?? observations).FirstOrDefault(i => Paths.Equals(i.PhysicalPath, group.Key));
            result.Add(new InstallationObservation(
                string.IsNullOrWhiteSpace(observed?.Id) ? Guid.NewGuid().ToString("N") : observed.Id,
                Path.GetFileName(group.Key), "Unknown", [group.Key], [])
            {
                PhysicalPath = group.Key,
                PassportIdentityAmbiguous = true
            });
        }
        foreach (var entry in available.Where(e => !conflicted.Contains(e.Id)))
        {
            var id = entry.Id.ToString("N");
            var executable = Path.Combine(entry.Path, entry.Executable);
            var matches = (discovered ?? observations).Where(i => Paths.Equals(i.PhysicalPath, entry.Path) &&
                Paths.Equals(i.MainExecutable, executable) && !i.PassportIdentityAmbiguous &&
                byPath[entry.Path].Length == 1).ToArray();
            var item = matches.Length == 1 ? matches[0] : new InstallationObservation("", entry.DetectedName,
                "Application", [entry.Path], []) { PhysicalPath = entry.Path, MainExecutable = executable };
            var old = previous.SingleOrDefault(p => p.CatalogId == id);
            if (old?.PhysicalPath != null && !Paths.Equals(old.PhysicalPath, item.PhysicalPath))
                changes.Add(new("CatalogPathChanged", old.Paths, item.Paths));
            foreach (var other in previous.Where(p => p.CatalogId != null && p.CatalogId != id &&
                         Paths.Equals(p.MainExecutable, executable) && p.Paths.Intersect(item.Paths, Paths).Any()))
                changes.Add(new("PossibleReplacement", other.Paths, item.Paths));
            result.Add(item with
            {
                Id = id,
                CatalogId = id,
                PassportIdentityAmbiguous = false,
                Folders = entry.Folders.Where(f => !CatalogStore.IsExcluded(entry, f.Path)).ToArray(),
                Exclusions = entry.Exclusions
            });
        }
        foreach (var item in result.Where(i => i.CatalogId == null))
            foreach (var former in previous.Where(p => p.CatalogId != null && p.Paths.Intersect(item.Paths, Paths).Any()))
                changes.Add(new("PossibleReplacement", former.Paths, item.Paths));
        return result.ToArray();
    }

    /// <summary>Read explicit associations without accessing any recorded folder or program.</summary>
    public static FolderAssociation[] FolderAssociations(string folder, string historyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var path = NormalizeRoot(folder);
        var history = Read(Path.GetFullPath(historyPath), null, false);
        var rows = history.Snapshots.Select((snapshot, index) => new { Snapshot = snapshot, Index = index })
            .SelectMany(s => (s.Snapshot.Installations ?? [])
            .Where(i => i.CatalogId != null)
            .SelectMany(i => i.Folders.Where(f => Paths.Equals(f.Path, path))
                .Select(f => new { Item = i, Folder = f, s.Snapshot, s.Index })));
        var intervals = new List<(FolderAssociation Association, int End)>();
        foreach (var group in rows.GroupBy(r => (Id: r.Item.CatalogId!, r.Folder.Role), new AssociationKeyComparer()))
        {
            var observations = group.OrderBy(r => r.Index).ToArray();
            var start = 0;
            for (var end = 0; end < observations.Length; end++)
            {
                if (end + 1 < observations.Length && observations[end + 1].Index == observations[end].Index + 1)
                    continue;
                var first = observations[start];
                var last = observations[end];
                intervals.Add((new(group.Key.Id, last.Item.ProductName, last.Item.PhysicalPath,
                    last.Folder.Path, group.Key.Role, first.Snapshot.CapturedAtUtc,
                    last.Snapshot.CapturedAtUtc, last.Index == history.Snapshots.Count - 1), last.Index));
                start = end + 1;
            }
        }
        return intervals.OrderByDescending(i => i.End).Select(i => i.Association).ToArray();
    }

    /// <summary>Summarize successful observations without probing recorded paths.</summary>
    public static InstallationTimeline[] Installations(string historyPath)
    {
        var history = Read(Path.GetFullPath(historyPath), null, false);
        var latest = history.Snapshots[^1];
        var rows = history.Snapshots.Select((snapshot, index) => new { Snapshot = snapshot, Index = index })
            .SelectMany(s => (s.Snapshot.Installations ?? [])
            .Select(i => new { Item = i, s.Snapshot, s.Index }));
        return rows.GroupBy(r => r.Item.Id, Paths).Select(g =>
        {
            var last = g.Last();
            var id = g.Key;
            var state = (latest.Installations ?? []).Any(i => Paths.Equals(i.Id, id)) ? "Observed" :
                (latest.UnresolvedInstallations ?? []).Any(i => Paths.Equals(i.Id, id)) ? "Unresolved" :
                HasCurrentUninstall(history, id, last.Index, last.Snapshot.CapturedAtUtc) ? "ConfirmedUninstall" : "NotObserved";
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

    // An observed return invalidates the state implied by earlier evidence, while
    // retaining that evidence as history. Legacy evidence has no snapshot count.
    private static bool HasCurrentUninstall(HistoryFile history, string id, int lastObservedIndex, DateTimeOffset lastSeen)
    {
        foreach (var evidence in history.Uninstalls.Where(e => Paths.Equals(e.InstallationId, id)))
        {
            if (evidence.AfterSnapshotCount is { } count)
            {
                if (count > lastObservedIndex && evidence.OccurredUtc >= lastSeen) return true;
            }
            else if (evidence.OccurredUtc > lastSeen) return true;
        }
        return false;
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
        using var gate = AcquireWriterLock(historyPath);
        var history = Read(historyPath, null, false);
        var latest = history.Snapshots[^1];
        bool HasId(InstallationObservation i) => Paths.Equals(i.Id, installationId);
        if ((latest.Installations ?? []).Any(HasId) || (latest.UnresolvedInstallations ?? []).Any(HasId))
            throw new InvalidOperationException("The installation is present or unresolved in the latest snapshot.");
        var seen = history.Snapshots.Select((s, index) => new { Snapshot = s, Index = index })
            .Where(s => (s.Snapshot.Installations ?? []).Any(HasId)).ToArray();
        if (seen.Length == 0 || occurredUtc < seen.Max(s => s.Snapshot.CapturedAtUtc) ||
            occurredUtc > DateTimeOffset.UtcNow)
            throw new ArgumentException("Provide a known installation and an event date after its last observation.");
        var last = seen[^1];
        if (HasCurrentUninstall(history, installationId, last.Index, last.Snapshot.CapturedAtUtc) ||
            history.Uninstalls.Any(e => Paths.Equals(e.InstallationId, installationId) && e.OccurredUtc >= occurredUtc))
            throw new InvalidOperationException("An external uninstall is already recorded.");
        history.Uninstalls.Add(new(installationId, occurredUtc.ToUniversalTime(), source.Trim())
            { AfterSnapshotCount = history.Snapshots.Count });
        Save(historyPath, history, overwrite: true);
    }

    public static ExternalUninstallEvidence[] UninstallEvidence(string historyPath) =>
        Read(Path.GetFullPath(historyPath), null, false).Uninstalls.ToArray();
}

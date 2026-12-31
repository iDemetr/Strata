using CORE.Plugins.Monitoring;
using System.Text.Json;

namespace CORE.Indexing;

public static partial class PathIndex
{
    internal static string MonitorScope(PathIndexDocument header) =>
        JsonSerializer.Serialize(new { header.Roots, header.AllVolumes, header.Topology }, Json);

    private static void CheckMonitorScope(PathIndexDocument header, string scope)
    {
        if (MonitorScope(header) != scope) throw new IOException("Index scope changed during monitoring. Restart monitoring.");
    }
    internal static IReadOnlyList<IndexNode> MonitorReadDirectory(string path) => new FileSystemSource().ReadDirectory(path);
    internal static void MonitorEnsureDirectory(string path) => EnsurePlainDirectory(path);
    internal static bool MonitorExcluded(string path, string output) => Excluded(path, output);
    internal static bool MonitorWithin(string path, string root) => Canonical(path) && Within(path, root);
    internal static IPathIndexSource MonitorVerifiedSource(VolumeEnumeration observation) =>
        new VerifiedVolumeSource(observation, new FileSystemSource());

    internal static PathIndexDocument MonitorReconcileVolumes(string path, VolumeEnumeration observation,
        IPathIndexSource source, DateTimeOffset now, string scope, CancellationToken cancellation,
        IReadOnlySet<string>? metadataInvalidations = null,
        Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata = null, bool refreshAllMetadata = false)
    {
        var progress = new IndexBuildProgress(null, cancellation);
        progress.Check();
        path = Full(path);
        var previous = OpenForUpdate(path, out var revision, progress);
        CheckMonitorScope(previous, scope);
        var rebuilt = BuildAllVolumesCore(new FixedTopologySource(observation), source, previous, now, path, progress);
        rebuilt = RestoreMonitorMetadata(previous, rebuilt, true, progress, metadataInvalidations) with {
            MonitorGaps = previous.MonitorGaps, MonitorCheckpointUtc = previous.MonitorCheckpointUtc
        };
        rebuilt = RefreshMonitorMetadata(rebuilt, readMetadata, refreshAllMetadata, progress);
        progress.Check();
        SaveCore(path, rebuilt, revision, true, previous, progress);
        return rebuilt;
    }

    private static PathIndexDocument RestoreMonitorMetadata(PathIndexDocument previous, PathIndexDocument rebuilt,
        bool compareVolumes, IndexBuildProgress progress, IReadOnlySet<string>? invalidations)
    {
        var old = new Dictionary<string, IndexEntry>(Paths);
        foreach (var entry in previous.Entries)
        {
            progress.Check();
            if (!entry.Stale && entry.Metadata != null) old.Add(entry.Path, entry);
        }
        if (old.Count == 0 && (invalidations == null || invalidations.Count == 0)) return rebuilt;
        var unwatched = invalidations is { Count: > 0 }
            ? previous.Roots.Where(invalidations.Contains).ToArray() : [];
        var volumes = compareVolumes ? new VolumeTopology.VolumeComparison(previous.Topology, rebuilt.Topology!) : null;
        var oldScopes = compareVolumes ? new SavedScopeResolver(previous) : null;
        var newScopes = compareVolumes ? new SavedScopeResolver(rebuilt) : null;
        bool MappingChanged(IndexMetadata? metadata)
        {
            if (oldScopes == null || metadata == null) return false;
            if (metadata.Conflict is { } conflict)
                return !oldScopes.SameTarget(newScopes!, conflict.LinkInfoPath) ||
                    !oldScopes.SameTarget(newScopes!, conflict.RelativePathCandidate);
            return metadata.ShortcutTarget is { } target && !oldScopes.SameTarget(newScopes!, target);
        }
        IndexEntry[]? changed = null;
        for (var i = 0; i < rebuilt.Entries.Length; i++)
        {
            progress.Check();
            var entry = rebuilt.Entries[i];
            // Inaccessible entries retain their last known historical evidence.
            if (entry.Stale) continue;
            // A stable shortcut can point at a different volume without a file event.
            old.TryGetValue(entry.Path, out var prior);
            if (invalidations?.Contains(entry.Path) == true || MappingChanged(prior?.Metadata) ||
                prior != null && unwatched.Length != 0 && unwatched.Any(root => Within(entry.Path, root)))
            {
                if (entry.Metadata != null)
                {
                    changed ??= (IndexEntry[])rebuilt.Entries.Clone();
                    changed[i] = entry with { Metadata = null };
                }
                continue;
            }
            if (prior == null ||
                entry.IsDirectory != prior.IsDirectory || entry.LastWriteUtc != prior.LastWriteUtc ||
                entry.SizeBytes != prior.SizeBytes || volumes?.SameVolume(entry.Path) == false ||
                ReferenceEquals(entry.Metadata, prior.Metadata)) continue;
            changed ??= (IndexEntry[])rebuilt.Entries.Clone();
            changed[i] = entry with { Metadata = prior.Metadata };
        }
        return changed == null ? rebuilt : rebuilt with { Entries = changed };
    }

    internal static IndexEntry? MonitorLookup(string path, string entry, string scope, out string revision)
    {
        using var connection = OpenIndexDatabase(Full(path), false);
        using var transaction = connection.BeginTransaction(deferred: true);
        CheckDatabaseSchema(connection, transaction);
        var header = ReadHeader(connection, transaction);
        CheckMonitorScope(header.Document, scope);
        revision = header.Revision;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE Path=$path";
        command.Parameters.AddWithValue("$path", entry);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadEntry(reader) : null;
    }

    // Advancing the checkpoint also invalidates the stored inventory.
    internal static string MonitorCheckpoint(string path, MonitorGap[] gaps, DateTimeOffset checkpoint, string scope,
        VolumeEnumeration? observation = null)
    {
        path = Full(path);
        EnsurePlainParent(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        using var connection = OpenIndexDatabase(path, true);
        using var transaction = connection.BeginTransaction();
        var hasInventory = CheckDatabaseSchema(connection, transaction);
        var (header, revision) = ReadHeader(connection, transaction);
        CheckMonitorScope(header, scope);
        var updated = header with {
            MonitorGaps = gaps,
            MonitorCheckpointUtc = checkpoint,
            Topology = observation == null ? header.Topology :
                VolumeTopology.Reconcile(observation, header.Topology, checkpoint)
        };
        Validate(updated);
        ClearInventory(connection, transaction, hasInventory);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Header SET Revision=$next, Document=$document WHERE Id=1 AND Revision=$old";
        command.Parameters.AddWithValue("$next", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$old", revision);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(updated, Json));
        if (command.ExecuteNonQuery() != 1) throw new IOException("Index changed during monitoring.");
        transaction.Commit();
        return MonitorScope(updated);
    }

    internal static void MonitorReconcile(string path, IPathIndexSource source, DateTimeOffset now, string scope,
        CancellationToken cancellation, IReadOnlySet<string>? metadataInvalidations = null,
        Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata = null, bool refreshAllMetadata = false)
    {
        var progress = new IndexBuildProgress(null, cancellation);
        progress.Check();
        path = Full(path);
        var previous = OpenForUpdate(path, out var revision, progress);
        CheckMonitorScope(previous, scope);
        // Keep the saved scope. Newly mounted volumes are never added by monitoring.
        var rebuilt = previous.Roots.Length == 0 ? previous :
            BuildCore(previous.Roots, source, previous, now, path, null, progress) with
            { AllVolumes = previous.AllVolumes, Topology = previous.Topology };
        rebuilt = RestoreMonitorMetadata(previous, rebuilt, false, progress, metadataInvalidations);
        rebuilt = RefreshMonitorMetadata(rebuilt, readMetadata, refreshAllMetadata, progress);
        progress.Check();
        SaveCore(path, rebuilt, revision, true, previous, progress);
    }

    private static PathIndexDocument RefreshMonitorMetadata(PathIndexDocument index,
        Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata, bool refreshAll, IndexBuildProgress progress)
    {
        if (readMetadata == null) return index;
        var blocked = index.Issues.Select(i => i.Path)
            .Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        IndexEntry[]? entries = null;
        for (var i = 0; i < index.Entries.Length; i++)
        {
            progress.Check();
            var entry = index.Entries[i];
            if (!MonitorMetadataEligible(index, entry, blocked) || !refreshAll && entry.Metadata != null &&
                entry.Metadata.Issue is not ("ChangedDuringRead" or "PeUnavailable" or "ShortcutUnavailable")) continue;
            var metadata = readMetadata(index, entry);
            progress.Check();
            if (metadata == null || !IndexMetadata.Valid(entry.Path, metadata))
                throw new InvalidDataException("Invalid observed index metadata.");
            entries ??= (IndexEntry[])index.Entries.Clone();
            entries[i] = entry with { Metadata = metadata };
        }
        return entries == null ? index : index with { Entries = entries };
    }

    private static bool MonitorMetadataEligible(PathIndexDocument index, IndexEntry entry, HashSet<string> blocked)
    {
        if (entry.IsDirectory || entry.Stale || entry.SizeBytes == null ||
            !(entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
              entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))) return false;
        for (string? p = entry.Path; p != null; p = Path.GetDirectoryName(p))
            if (blocked.Contains(p)) return false;
        return !index.AllVolumes || MonitorVolume(index, entry.Path) != null;
    }

    private static (IndexedVolume Volume, string Mount)? MonitorVolume(PathIndexDocument index, string path)
    {
        (IndexedVolume Volume, string Mount)? best = null;
        bool ambiguous = false;
        foreach (var volume in index.Topology?.Volumes ?? [])
            foreach (var mount in volume.Mounts)
            {
                if (!Within(path, mount)) continue;
                if (best == null || mount.Length > best.Value.Mount.Length)
                {
                    best = (volume, mount);
                    ambiguous = false;
                }
                else if (mount.Length == best.Value.Mount.Length) ambiguous = true;
            }
        return !ambiguous && best.HasValue && best.Value.Volume.Available ? best : null;
    }
}

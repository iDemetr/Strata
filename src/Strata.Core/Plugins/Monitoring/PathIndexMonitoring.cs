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
        IPathIndexSource source, DateTimeOffset now, string scope, CancellationToken cancellation)
    {
        path = Full(path);
        var previous = OpenForUpdate(path, out var revision);
        CheckMonitorScope(previous, scope);
        var rebuilt = BuildAllVolumes(new FixedTopologySource(observation), source, previous, now, path);
        var old = previous.Entries.ToDictionary(e => e.Path, Paths);
        rebuilt = rebuilt with
        {
            Entries = rebuilt.Entries.Select(e =>
                VolumeTopology.SameVolume(e.Path, previous.Topology, rebuilt.Topology!) &&
                old.TryGetValue(e.Path, out var prior) && !e.Stale && !prior.Stale &&
                e.IsDirectory == prior.IsDirectory && e.LastWriteUtc == prior.LastWriteUtc &&
                e.SizeBytes == prior.SizeBytes ? e with { Metadata = prior.Metadata } : e).ToArray(),
            MonitorGaps = previous.MonitorGaps, MonitorCheckpointUtc = previous.MonitorCheckpointUtc
        };
        cancellation.ThrowIfCancellationRequested();
        SaveCore(path, rebuilt, revision, true, previous);
        return rebuilt;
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

    // Only the header changes here. The revision check prevents overwriting another writer.
    internal static void MonitorCheckpoint(string path, MonitorGap[] gaps, DateTimeOffset checkpoint, string scope)
    {
        path = Full(path);
        EnsurePlainParent(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        using var connection = OpenIndexDatabase(path, true);
        using var transaction = connection.BeginTransaction();
        CheckDatabaseSchema(connection, transaction);
        var (header, revision) = ReadHeader(connection, transaction);
        CheckMonitorScope(header, scope);
        var updated = header with { MonitorGaps = gaps, MonitorCheckpointUtc = checkpoint };
        Validate(updated);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE Header SET Revision=$next, Document=$document WHERE Id=1 AND Revision=$old";
        command.Parameters.AddWithValue("$next", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$old", revision);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(updated, Json));
        if (command.ExecuteNonQuery() != 1) throw new IOException("Index changed during monitoring.");
        transaction.Commit();
    }

    internal static void MonitorReconcile(string path, IPathIndexSource source, DateTimeOffset now, string scope,
        CancellationToken cancellation)
    {
        path = Full(path);
        var previous = OpenForUpdate(path, out var revision);
        CheckMonitorScope(previous, scope);
        // Keep the saved scope. Newly mounted volumes are never added by monitoring.
        var rebuilt = previous.Roots.Length == 0 ? previous :
            Build(previous.Roots, source, previous, now, path) with
            { AllVolumes = previous.AllVolumes, Topology = previous.Topology };
        var old = previous.Entries.ToDictionary(e => e.Path, Paths);
        rebuilt = rebuilt with
        {
            Entries = rebuilt.Entries.Select(e =>
                old.TryGetValue(e.Path, out var prior) && !e.Stale && !prior.Stale &&
                e.IsDirectory == prior.IsDirectory && e.LastWriteUtc == prior.LastWriteUtc &&
                e.SizeBytes == prior.SizeBytes ? e with { Metadata = prior.Metadata } : e).ToArray()
        };
        cancellation.ThrowIfCancellationRequested();
        SaveCore(path, rebuilt, revision, true, previous);
    }
}

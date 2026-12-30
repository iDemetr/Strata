using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CORE.Indexing;

public sealed record IndexUpdateSummary(int AppliedChanges, int CoverageIssues, string Revision);

public static partial class PathIndex
{
    // Include each affected subtree and its ancestors. This also covers destinations
    // and paths introduced by earlier changes in the same batch.
    private static IndexEntry[] ReadChangeSlice(SqliteConnection connection, SqliteTransaction transaction,
        IndexChange[] changes)
    {
        var entries = new Dictionary<string, IndexEntry>(Paths);
        var paths = new HashSet<string>(Paths);
        foreach (var change in changes)
        {
            if (change == null || !Canonical(change.Path) ||
                change.Destination != null && !Canonical(change.Destination))
                throw new ArgumentException("Change paths must be absolute and canonical.");
            paths.Add(change.Path);
            if (change.Destination != null) paths.Add(change.Destination);
        }
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE Path=$path OR (Path >= $lower AND Path < $upper)";
        var exact = command.Parameters.AddWithValue("$path", "");
        var lower = command.Parameters.AddWithValue("$lower", "");
        var upper = command.Parameters.AddWithValue("$upper", "");
        command.Prepare();
        foreach (var path in paths)
        {
            var prefix = Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
            exact.Value = path;
            lower.Value = prefix;
            upper.Value = prefix[..^1] + (char)(Path.DirectorySeparatorChar + 1);
            using (var reader = command.ExecuteReader())
                while (reader.Read()) { var entry = ReadEntry(reader); entries[entry.Path] = entry; }
        }
        // Ancestors are exact lookups, so unrelated siblings are never loaded.
        command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE Path=$path";
        var ancestors = new HashSet<string>(Paths);
        foreach (var path in paths)
            for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
                ancestors.Add(parent);
        foreach (var parent in ancestors)
        {
            exact.Value = parent;
            using var reader = command.ExecuteReader();
            if (reader.Read()) { var entry = ReadEntry(reader); entries[entry.Path] = entry; }
        }
        return entries.Values.ToArray();
    }

    internal static IndexUpdateSummary ApplyDatabase(string path, IndexChange[] changes,
        DateTimeOffset? now = null, string? expectedRevision = null,
        Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(changes);
        path = Full(path);
        if (!IsDatabase(path)) throw new InvalidDataException("Expected a Strata SQLite index.");
        EnsurePlainParent(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        try
        {
            using var connection = OpenIndexDatabase(path, true);
            using var transaction = connection.BeginTransaction();
            var hasInventory = CheckDatabaseSchema(connection, transaction);
            var (header, revision) = ReadHeader(connection, transaction);
            if (expectedRevision != null && expectedRevision != revision)
                throw new IOException("Index changed during the update.");
            var original = ReadChangeSlice(connection, transaction, changes);
            // The same validation and event rules govern both storage representations.
            var result = Apply(header with { Entries = original }, changes, now);
            cancellation.ThrowIfCancellationRequested();
            if (result.Entries.Any(e => Excluded(e.Path, path)))
                throw new InvalidDataException("An index cannot contain its own database files.");
            if (readMetadata != null)
            {
                // A watcher can report a change without a change in observed file statistics.
                // Re-read its metadata, but do not journal an unconfirmed modification.
                if (changes is [{ Kind: IndexChangeKind.Modify } change] &&
                    original.FirstOrDefault(e => Paths.Equals(e.Path, change.Path)) is { } prior &&
                    prior.LastWriteUtc == change.Node?.LastWriteUtc && prior.SizeBytes == change.Node?.SizeBytes)
                    result = result with { Journal = Pruned(header.Journal, result.RefreshedUtc) };
                var exact = changes.Where(c => c.Kind is IndexChangeKind.Create or IndexChangeKind.Modify)
                    .Select(c => c.Path).ToHashSet(Paths);
                var destinations = changes.Where(c => c.Kind == IndexChangeKind.Move && c.Destination != null)
                    .Select(c => c.Destination!).ToArray();
                var blocked = result.Issues.Select(i => i.Path)
                    .Concat(result.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
                var entries = result.Entries;
                for (var i = 0; i < entries.Length; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var entry = entries[i];
                    if (!(exact.Contains(entry.Path) || destinations.Any(p => Within(entry.Path, p))) ||
                        !MonitorMetadataEligible(result, entry, blocked)) continue;
                    var metadata = readMetadata(result, entry);
                    cancellation.ThrowIfCancellationRequested();
                    if (metadata == null || !IndexMetadata.Valid(entry.Path, metadata))
                        throw new InvalidDataException("Invalid observed index metadata.");
                    entries[i] = entry with { Metadata = metadata };
                }
            }
            var before = original.ToDictionary(e => e.Path, Paths);
            var after = result.Entries.ToDictionary(e => e.Path, Paths);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM Entries WHERE Path=$path";
            var key = command.Parameters.AddWithValue("$path", "");
            command.Prepare();
            foreach (var old in before.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                if (after.TryGetValue(old.Path, out var updated) && old == updated) continue;
                key.Value = old.Path;
                command.ExecuteNonQuery();
            }
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO Entries (Path, IsDirectory, LastWrite, LastSeen, Stale, SizeBytes, Metadata)
                VALUES ($path, $directory, $write, $seen, $stale, $size, $metadata)
                """;
            foreach (var name in new[] { "$path", "$directory", "$write", "$seen", "$stale", "$size", "$metadata" })
                command.Parameters.AddWithValue(name, DBNull.Value);
            command.Prepare();
            foreach (var entry in after.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                if (before.TryGetValue(entry.Path, out var old) && old == entry) continue;
                command.Parameters["$path"].Value = entry.Path;
                command.Parameters["$directory"].Value = entry.IsDirectory ? 1 : 0;
                command.Parameters["$write"].Value = entry.LastWriteUtc?.ToString("O", CultureInfo.InvariantCulture) as object ?? DBNull.Value;
                command.Parameters["$seen"].Value = entry.LastSeenUtc.ToString("O", CultureInfo.InvariantCulture);
                command.Parameters["$stale"].Value = entry.Stale ? 1 : 0;
                command.Parameters["$size"].Value = entry.SizeBytes as object ?? DBNull.Value;
                command.Parameters["$metadata"].Value = entry.Metadata == null ? DBNull.Value : JsonSerializer.Serialize(entry.Metadata, Json);
                command.ExecuteNonQuery();
            }
            var nextRevision = Guid.NewGuid().ToString("N");
            ClearInventory(connection, transaction, hasInventory);
            command.Parameters.Clear();
            command.CommandText = "UPDATE Header SET Revision=$revision, Document=$document WHERE Id=1 AND Revision=$previous";
            command.Parameters.AddWithValue("$revision", nextRevision);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(result with { Entries = [] }, Json));
            command.Parameters.AddWithValue("$previous", revision);
            if (command.ExecuteNonQuery() != 1) throw new IOException("Index changed during the update.");
            cancellation.ThrowIfCancellationRequested();
            transaction.Commit();
            return new(changes.Length, result.Issues.Length, nextRevision);
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or FormatException or InvalidCastException)
        {
            throw new IOException("Cannot update the index database.", ex);
        }
    }
}

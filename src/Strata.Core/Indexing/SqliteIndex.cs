using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CORE.Indexing;

public static partial class PathIndex
{
    private const int SqliteApplicationId = 0x53545241;
    private const string HeaderSchema = "CREATE TABLE Header (Id INTEGER PRIMARY KEY CHECK (Id = 1), Revision TEXT NOT NULL, Document TEXT NOT NULL)";
    private const string EntriesSchema = "CREATE TABLE Entries (Path TEXT COLLATE STRATA_PATH PRIMARY KEY NOT NULL, IsDirectory INTEGER NOT NULL, LastWrite TEXT, LastSeen TEXT NOT NULL, Stale INTEGER NOT NULL, SizeBytes INTEGER, Metadata TEXT) WITHOUT ROWID";
    private const string InventorySchema = "CREATE TABLE Inventory (Id INTEGER PRIMARY KEY CHECK (Id = 1), Revision TEXT NOT NULL, Payload BLOB NOT NULL)";
    private const int InventoryLimit = 16 * 1024 * 1024;
    private const string EntryColumns = "Path, IsDirectory, LastWrite, LastSeen, Stale, SizeBytes, Metadata";

    // SQLite's built-in NOCASE and LIKE do not implement OrdinalIgnoreCase.
    private static SqliteConnection OpenIndexDatabase(string path, bool writable)
    {
        EnsurePlainParent(path);
        EnsurePlainFile(path);
        CheckSidecars(path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = writable ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            connection.EnableExtensions(false);
            RegisterPathCollation(connection);
            connection.CreateFunction<string, string, long>("strata_contains",
                (value, query) => value.Contains(query, StringComparison.OrdinalIgnoreCase) ? 1L : 0L,
                isDeterministic: true);
            connection.CreateFunction<string, string>("strata_name",
                value => Path.GetFileName(Path.TrimEndingDirectorySeparator(value)), isDeterministic: true);
            using var setup = connection.CreateCommand();
            setup.CommandText = "PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF;";
            setup.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void CheckSidecars(string path)
    {
        foreach (var suffix in new[] { "-journal", "-wal", "-shm" })
        {
            try
            {
                _ = File.GetAttributes(path + suffix);
                throw new IOException("An index database sidecar already exists.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static bool CheckDatabaseSchema(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA application_id";
        if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != SqliteApplicationId)
            throw new InvalidDataException("Not a Strata index database.");
        command.CommandText = "SELECT type, name, sql FROM sqlite_master WHERE name NOT GLOB 'sqlite_*' ORDER BY name";
        using var reader = command.ExecuteReader();
        var expected = new[] { ("table", "Entries", EntriesSchema), ("table", "Header", HeaderSchema),
            ("table", "Inventory", InventorySchema) };
        var i = 0;
        while (reader.Read())
        {
            if (i >= expected.Length || reader.GetString(0) != expected[i].Item1 ||
                reader.GetString(1) != expected[i].Item2 || reader.GetString(2) != expected[i].Item3)
                throw new InvalidDataException("Unexpected index database schema.");
            i++;
        }
        if (i is not (2 or 3)) throw new InvalidDataException("Incomplete index database schema.");
        return i == 3;
    }

    private static (PathIndexDocument Document, string Revision) ReadHeader(
        SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Id, Revision, Document FROM Header";
        using var reader = command.ExecuteReader();
        if (!reader.Read() || reader.GetInt64(0) != 1)
            throw new InvalidDataException("Missing index database header.");
        var revision = reader.GetString(1);
        if (!Guid.TryParseExact(revision, "N", out _))
            throw new InvalidDataException("Invalid index database revision.");
        var document = JsonSerializer.Deserialize<PathIndexDocument>(reader.GetString(2), Json)
            ?? throw new InvalidDataException("Invalid index database header.");
        if (document.Entries is not { Length: 0 } || reader.Read())
            throw new InvalidDataException("Invalid index database header.");
        Validate(document);
        return (document, revision);
    }

    // Legacy NULL has no provenance. JSON strings mark known absence and
    // cannot be mistaken for an observed metadata object.
    private const string NotRequested = "\"NotRequested\"";
    private const string Invalidated = "\"Invalidated\"";

    private static object StoredMetadata(IndexEntry entry) => entry.MissingMetadata switch
    {
        MetadataAbsence.NotRequested => NotRequested,
        MetadataAbsence.Invalidated => Invalidated,
        _ => entry.Metadata == null ? DBNull.Value : JsonSerializer.Serialize(entry.Metadata, Json)
    };

    private static IndexEntry ReadEntry(SqliteDataReader reader)
    {
        var directory = reader.GetInt64(1);
        var stale = reader.GetInt64(4);
        if (directory is not (0 or 1) || stale is not (0 or 1))
            throw new InvalidDataException("Invalid index database entry.");
        DateTimeOffset ParseDate(int ordinal) => DateTimeOffset.ParseExact(reader.GetString(ordinal),
            "O", CultureInfo.InvariantCulture, DateTimeStyles.None);
        var entry = new IndexEntry(reader.GetString(0), directory == 1, reader.IsDBNull(2) ? null : ParseDate(2),
            ParseDate(3), stale == 1, reader.IsDBNull(5) ? null : reader.GetInt64(5));
        if (reader.IsDBNull(6)) return entry;
        var stored = reader.GetString(6);
        return stored switch
        {
            NotRequested => entry with { MissingMetadata = MetadataAbsence.NotRequested },
            Invalidated => entry with { MissingMetadata = MetadataAbsence.Invalidated },
            _ => entry with { Metadata = JsonSerializer.Deserialize<IndexMetadata>(stored, Json)
                ?? throw new InvalidDataException("Invalid index entry metadata.") }
        };
    }

    internal static PathIndexDocument ReadDatabase(string path, out string revision, bool evidenceOnly = false,
        IndexBuildProgress? progress = null)
        => ReadDatabaseCore(path, out revision, out _, false, false, evidenceOnly, progress);

    internal static (PathIndexDocument Index, string Revision, byte[]? Payload) LoadInventorySnapshot(
        string path, bool includeStored, EntryProjection? projection = null)
    {
        var index = ReadDatabaseCore(path, out var revision, out var payload, true, includeStored, false, null, projection);
        return (index with { Journal = Pruned(index.Journal, DateTimeOffset.UtcNow) }, revision, payload);
    }

    private static byte[]? ReadInventory(SqliteConnection connection, SqliteTransaction transaction, string revision)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // Check the SQLite type and byte length before materializing any blob.
        command.CommandText = "SELECT Id, Revision, typeof(Payload), length(Payload) FROM Inventory";
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read()) return null;
            if (reader.GetInt64(0) != 1 || reader.GetString(1) != revision ||
                reader.GetString(2) != "blob" || reader.GetInt64(3) is <= 0 or > InventoryLimit ||
                reader.Read())
                throw new InvalidDataException("Invalid stored inventory or revision.");
        }
        command.CommandText = "SELECT Payload FROM Inventory WHERE Id=1";
        return command.ExecuteScalar() as byte[] ?? throw new InvalidDataException("Missing stored inventory.");
    }

    // All writes that advance the header revision must invalidate the previous observation.
    private static void ClearInventory(SqliteConnection connection, SqliteTransaction transaction, bool hasInventory)
    {
        if (!hasInventory) return;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM Inventory";
        command.ExecuteNonQuery();
    }

    internal sealed record EntryProjection(Action<string, bool> Observe, Func<IndexEntry, bool> Retain);

    // Both passes must see the same revision. Never expose a partial document
    // through Load or use it as the basis for updating a saved index.
    internal static PathIndexDocument ReadProjection(string path, EntryProjection projection)
    {
        path = Full(path);
        if (!IsDatabase(path)) return Decode(File.ReadAllBytes(path));
        return ReadDatabaseCore(path, out _, out _, false, false, false, null, projection);
    }

    private static PathIndexDocument ReadDatabaseCore(string path, out string revision, out byte[]? payload,
        bool inventorySnapshot, bool includeStored, bool evidenceOnly, IndexBuildProgress? progress,
        EntryProjection? projection = null)
    {
        try
        {
            progress?.Check();
            using var connection = OpenIndexDatabase(Full(path), false);
            using var transaction = connection.BeginTransaction(deferred: true);
            var hasInventory = CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction);
            payload = inventorySnapshot && includeStored && hasInventory
                ? ReadInventory(connection, transaction, header.Revision) : null;
            if (inventorySnapshot && includeStored && payload == null)
                throw new InvalidDataException("No saved inventory observations.");
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var filter = evidenceOnly
                ? " WHERE (IsDirectory=1 AND Stale=1) OR (IsDirectory=0 AND lower(substr(Path,-4)) IN ('.exe','.lnk'))"
                : "";
            if (projection is { } plan)
            {
                command.CommandText = "SELECT Path, IsDirectory FROM Entries ORDER BY Path";
                using var paths = command.ExecuteReader();
                while (paths.Read()) plan.Observe(paths.GetString(0), paths.GetInt64(1) == 1);
            }
            command.CommandText = $"SELECT {EntryColumns} FROM Entries{filter} ORDER BY Path";
            var entries = new List<IndexEntry>();
            string? previous = null;
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                {
                    progress?.Check();
                    var entry = ReadEntry(reader);
                    if (projection is { } selection)
                    {
                        if (!ValidEntry(entry, header.Document.Roots) ||
                            previous != null && Paths.Compare(previous, entry.Path) >= 0)
                            throw new InvalidDataException("Invalid path index.");
                        previous = entry.Path;
                        if (!selection.Retain(entry)) continue;
                    }
                    entries.Add(entry);
                    progress?.Loaded();
                }
            progress?.Check();
            var document = header.Document with { Entries = entries.ToArray() };
            if (projection == null) Validate(document, progress);
            progress?.Check();
            transaction.Commit();
            revision = header.Revision;
            return document;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read the index database.", ex);
        }
    }

    internal static IndexEntry[] SearchDatabase(string path, string query, IndexSearchMode mode, out IndexIssue[] issues)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        try
        {
            using var connection = OpenIndexDatabase(Full(path), false);
            using var transaction = connection.BeginTransaction(deferred: true);
            CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction).Document;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var value = mode == IndexSearchMode.Path ? "Path" : "strata_name(Path)";
            command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE strata_contains({value}, $query) = 1 ORDER BY Path";
            command.Parameters.AddWithValue("$query", query);
            var entries = new List<IndexEntry>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) entries.Add(ReadEntry(reader));
            var matches = entries.ToArray();
            Validate(header with { Entries = matches });
            transaction.Commit();
            issues = header.Issues;
            return matches;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot search the index database.", ex);
        }
    }

    internal static (PathIndexDocument Header, long Count, long Stale) DatabaseStatus(string path)
    {
        try
        {
            using var connection = OpenIndexDatabase(Full(path), false);
            using var transaction = connection.BeginTransaction(deferred: true);
            CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction).Document;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT count(*), coalesce(sum(Stale), 0) FROM Entries";
            using var reader = command.ExecuteReader();
            if (!reader.Read()) throw new InvalidDataException("Invalid index database counts.");
            var count = reader.GetInt64(0);
            var stale = reader.GetInt64(1);
            if (stale < 0 || stale > count) throw new InvalidDataException("Invalid index database counts.");
            reader.Close();
            transaction.Commit();
            return (header, count, stale);
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot inspect the index database.", ex);
        }
    }

    internal static void WriteDatabase(string path, PathIndexDocument index, string? expectedRevision,
        PathIndexDocument? previous = null, IndexBuildProgress? progress = null, string? revision = null,
        byte[]? inventory = null)
    {
        progress?.Check();
        Validate(index, progress);
        if (inventory != null && (inventory.Length == 0 || inventory.Length > InventoryLimit || revision == null) ||
            revision != null && !Guid.TryParseExact(revision, "N", out _))
            throw new InvalidDataException("Invalid inventory payload or revision.");
        revision ??= Guid.NewGuid().ToString("N");
        path = Full(path);
        if (index.Entries.Any(e => Excluded(e.Path, path)))
            throw new InvalidDataException("An index cannot contain its own database files.");
        EnsurePlainParent(path);
        CheckSidecars(path);
        var reserved = false;
        if (expectedRevision == null)
        {
            // Reserve the name exclusively before SQLite opens it.
            using var created = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            reserved = true;
        }
        else EnsurePlainFile(path);
        try
        {
            using var connection = OpenIndexDatabase(path, true);
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            bool hasInventory;
            if (expectedRevision == null)
            {
                command.CommandText = $"PRAGMA application_id={SqliteApplicationId}; {HeaderSchema}; {EntriesSchema};";
                command.ExecuteNonQuery();
                hasInventory = false;
            }
            else
            {
                hasInventory = CheckDatabaseSchema(connection, transaction);
                if (ReadHeader(connection, transaction).Revision != expectedRevision)
                    throw new IOException("Index changed during the update.");
            }
            if (hasInventory)
            {
                command.CommandText = "DELETE FROM Inventory";
                command.ExecuteNonQuery();
            }
            else if (inventory != null)
            {
                command.CommandText = InventorySchema;
                command.ExecuteNonQuery();
            }

            // Sorted snapshots can be compared without retaining a second path map.
            var orderedPrevious = expectedRevision != null && previous != null &&
                StrictlyOrdered(previous.Entries, progress) && StrictlyOrdered(index.Entries, progress);
            Dictionary<string, IndexEntry?>? remaining = orderedPrevious ? null : new(Paths);
            if (!orderedPrevious && expectedRevision != null && previous != null)
            {
                remaining!.EnsureCapacity(previous.Entries.Length);
                foreach (var old in previous.Entries)
                {
                    progress?.Check();
                    remaining.Add(old.Path, old);
                    progress?.Tick();
                }
            }
            else if (!orderedPrevious && expectedRevision != null)
            {
                command.CommandText = "SELECT Path FROM Entries";
                using var reader = command.ExecuteReader();
                while (reader.Read()) remaining!.Add(reader.GetString(0), null);
            }
            command.CommandText = """
                INSERT INTO Entries (Path, IsDirectory, LastWrite, LastSeen, Stale, SizeBytes, Metadata)
                VALUES ($path, $directory, $write, $seen, $stale, $size, $metadata)
                ON CONFLICT(Path) DO UPDATE SET Path=excluded.Path, IsDirectory=excluded.IsDirectory,
                    LastWrite=excluded.LastWrite, LastSeen=excluded.LastSeen, Stale=excluded.Stale,
                    SizeBytes=excluded.SizeBytes, Metadata=excluded.Metadata
                WHERE Path COLLATE BINARY IS NOT excluded.Path OR IsDirectory IS NOT excluded.IsDirectory
                    OR LastWrite IS NOT excluded.LastWrite OR LastSeen IS NOT excluded.LastSeen
                    OR Stale IS NOT excluded.Stale OR SizeBytes IS NOT excluded.SizeBytes
                    OR Metadata IS NOT excluded.Metadata
                """;
            foreach (var name in new[] { "$path", "$directory", "$write", "$seen", "$stale", "$size", "$metadata" })
                command.Parameters.AddWithValue(name, DBNull.Value);
            command.Prepare();
            using var seenCommand = connection.CreateCommand();
            seenCommand.Transaction = transaction;
            seenCommand.CommandText = "UPDATE Entries SET LastSeen=$seen WHERE Path >= $first AND Path <= $last AND Stale=0";
            var seenValue = seenCommand.Parameters.AddWithValue("$seen", "");
            var firstPath = seenCommand.Parameters.AddWithValue("$first", "");
            var lastPath = seenCommand.Parameters.AddWithValue("$last", "");
            seenCommand.Prepare();
            string? firstSeenPath = null, lastSeenPath = null;
            DateTimeOffset seenTime = default;
            var seenCount = 0;
            void FlushSeen()
            {
                if (seenCount == 0) return;
                progress?.Check();
                seenValue.Value = seenTime.ToString("O", CultureInfo.InvariantCulture);
                firstPath.Value = firstSeenPath!;
                lastPath.Value = lastSeenPath!;
                seenCommand.ExecuteNonQuery();
                for (var i = 0; i < seenCount; i++)
                {
                    progress?.Saved();
                    progress?.Check();
                }
                seenCount = 0;
                firstSeenPath = lastSeenPath = null;
            }
            var previousPosition = 0;
            foreach (var entry in index.Entries)
            {
                progress?.Check();
                IndexEntry? old = null;
                if (orderedPrevious)
                {
                    var entries = previous!.Entries;
                    while (previousPosition < entries.Length && Paths.Compare(entries[previousPosition].Path, entry.Path) < 0)
                    {
                        // A missing previous path must not be included in the update range.
                        FlushSeen();
                        progress?.Check();
                        progress?.Tick();
                        previousPosition++;
                    }
                    if (previousPosition < entries.Length && Paths.Compare(entries[previousPosition].Path, entry.Path) == 0)
                        old = entries[previousPosition++];
                }
                else remaining!.Remove(entry.Path, out old);
                if (orderedPrevious && old is { Stale: false } && !entry.Stale &&
                    string.Equals(old.Path, entry.Path, StringComparison.Ordinal) &&
                    old.IsDirectory == entry.IsDirectory &&
                    (old.LastWriteUtc is { } oldWrite
                        ? entry.LastWriteUtc is { } newWrite && oldWrite.EqualsExact(newWrite)
                        : entry.LastWriteUtc == null) &&
                    old.SizeBytes == entry.SizeBytes && old.Metadata == entry.Metadata && old.MissingMetadata == entry.MissingMetadata &&
                    !old.LastSeenUtc.EqualsExact(entry.LastSeenUtc))
                {
                    if (seenCount > 0 && !seenTime.EqualsExact(entry.LastSeenUtc)) FlushSeen();
                    if (seenCount == 0)
                    {
                        firstSeenPath = entry.Path;
                        seenTime = entry.LastSeenUtc;
                    }
                    lastSeenPath = entry.Path;
                    if (++seenCount == 4096) FlushSeen();
                    continue;
                }
                FlushSeen();
                if (old == entry)
                {
                    progress?.Saved();
                    continue;
                }
                command.Parameters["$path"].Value = entry.Path;
                command.Parameters["$directory"].Value = entry.IsDirectory ? 1 : 0;
                command.Parameters["$write"].Value = entry.LastWriteUtc?.ToString("O", CultureInfo.InvariantCulture) as object ?? DBNull.Value;
                command.Parameters["$seen"].Value = entry.LastSeenUtc.ToString("O", CultureInfo.InvariantCulture);
                command.Parameters["$stale"].Value = entry.Stale ? 1 : 0;
                command.Parameters["$size"].Value = entry.SizeBytes as object ?? DBNull.Value;
                command.Parameters["$metadata"].Value = StoredMetadata(entry);
                command.ExecuteNonQuery();
                progress?.Saved();
            }
            FlushSeen();
            command.Parameters.Clear();
            command.CommandText = "DELETE FROM Entries WHERE Path=$path";
            var deletePath = command.Parameters.AddWithValue("$path", "");
            command.Prepare();
            void DeletePath(string old)
            {
                progress?.Check();
                progress?.Tick();
                deletePath.Value = old;
                command.ExecuteNonQuery();
            }
            if (orderedPrevious)
            {
                var currentPosition = 0;
                foreach (var old in previous!.Entries)
                {
                    progress?.Check();
                    progress?.Tick();
                    while (currentPosition < index.Entries.Length && Paths.Compare(index.Entries[currentPosition].Path, old.Path) < 0)
                    {
                        progress?.Check();
                        progress?.Tick();
                        currentPosition++;
                    }
                    if (currentPosition == index.Entries.Length || Paths.Compare(index.Entries[currentPosition].Path, old.Path) != 0)
                        DeletePath(old.Path);
                }
            }
            else
                foreach (var old in remaining!.Keys) DeletePath(old);
            command.Parameters.Clear();
            command.CommandText = "INSERT OR REPLACE INTO Header (Id, Revision, Document) VALUES (1, $revision, $document)";
            command.Parameters.AddWithValue("$revision", revision);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(index with { Entries = [] }, Json));
            command.ExecuteNonQuery();
            if (inventory != null)
            {
                command.Parameters.Clear();
                command.CommandText = "INSERT INTO Inventory (Id, Revision, Payload) VALUES (1, $revision, $payload)";
                command.Parameters.AddWithValue("$revision", revision);
                command.Parameters.AddWithValue("$payload", inventory);
                command.ExecuteNonQuery();
            }
            progress?.Check();
            transaction.Commit();
            reserved = false;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException)
        {
            throw new IOException("Cannot write the index database.", ex);
        }
        finally
        {
            if (reserved && File.Exists(path))
            {
                EnsurePlainParent(path);
                EnsurePlainFile(path);
                File.Delete(path);
            }
        }
    }
}

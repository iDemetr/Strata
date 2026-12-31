namespace CORE.Indexing;

public static partial class PathIndex
{
    /// <summary>Load only directory and source evidence needed for corroboration.</summary>
    public static PathIndexDocument LoadCorroboration(string path)
    {
        path = Full(path);
        if (!IsDatabase(path))
        {
            var legacy = Decode(File.ReadAllBytes(path));
            return legacy with
            {
                Entries = legacy.Entries.Where(IsCorroborationEntry).ToArray(),
                Journal = null
            };
        }
        try
        {
            using var connection = OpenIndexDatabase(path, false);
            using var transaction = connection.BeginTransaction(deferred: true);
            CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction).Document;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE IsDirectory=1 OR " +
                "(IsDirectory=0 AND (lower(substr(Path,-4)) IN ('.exe','.acf') OR " +
                "strata_name(Path) = 'AppxManifest.xml' COLLATE STRATA_PATH)) ORDER BY Path";
            var entries = new List<IndexEntry>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) entries.Add(ReadEntry(reader));
            var document = header with { Entries = entries.ToArray(), Journal = null };
            Validate(document);
            transaction.Commit();
            return document;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or
            System.Text.Json.JsonException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read the index database.", ex);
        }
    }

    // Keep this predicate aligned with the SQL filter above. A saved mount alias
    // can change the parent of a manifest, so do not filter by parent name here.
    internal static bool IsCorroborationEntry(IndexEntry e) => e.IsDirectory ||
        e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        e.Path.EndsWith(".acf", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(e.Path.AsSpan()).Equals("AppxManifest.xml", StringComparison.OrdinalIgnoreCase);
}

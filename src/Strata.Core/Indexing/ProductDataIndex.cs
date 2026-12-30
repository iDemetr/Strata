namespace CORE.Indexing;

public static partial class PathIndex
{
    internal sealed record ProductDataObservations(IndexEntry[] Entries, DateTimeOffset RefreshedUtc, string[] Gaps);

    // All exact lookups share a read transaction. No indexed path is opened.
    internal static ProductDataObservations ReadProductDataObservations(string indexPath, string[] paths)
    {
        if (paths.Length > 3329 || paths.Any(p => !Canonical(p)))
            throw new ArgumentException("Invalid product data lookup.");
        indexPath = Full(indexPath);
        if (!IsDatabase(indexPath)) throw new InvalidDataException("A saved SQLite index is required.");
        try
        {
            using var connection = OpenIndexDatabase(indexPath, false);
            using var transaction = connection.BeginTransaction(deferred: true);
            CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction).Document;
            var roots = header.Roots.OrderByDescending(r => r.Length).ToArray();
            var gaps = header.Issues.Select(i => i.Path).Where(g => paths.Any(p => Within(p, g)))
                .Concat(paths.Where(p => !roots.Any(r => Within(p, r)))).ToHashSet(Paths);
            var entries = new List<IndexEntry>();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE Path=$path";
            var parameter = command.Parameters.Add("$path", Microsoft.Data.Sqlite.SqliteType.Text);
            foreach (var path in paths)
            {
                if (!roots.Any(r => Within(path, r))) continue;
                parameter.Value = path;
                using var reader = command.ExecuteReader();
                if (!reader.Read()) continue;
                var entry = ReadEntry(reader);
                ValidateScopedEntry(entry, roots);
                if (!Paths.Equals(entry.Path, path)) throw new InvalidDataException("Unexpected index entry.");
                entries.Add(entry);
            }
            // A stale ancestor makes a descendant unavailable even when its own flag is clear.
            command.CommandText = "SELECT IsDirectory, Stale FROM Entries WHERE Path=$path";
            var ancestors = new HashSet<string>(Paths);
            foreach (var path in paths)
                for (var parent = Path.GetDirectoryName(path); parent != null && roots.Any(r => Within(parent, r));
                    parent = Path.GetDirectoryName(parent))
                {
                    if (!ancestors.Add(parent)) break;
                    if (ancestors.Count > 16384) throw new InvalidDataException("Too many product data ancestors.");
                    parameter.Value = parent;
                    using var reader = command.ExecuteReader();
                    if (!reader.Read() || reader.GetInt64(0) != 1 || reader.GetInt64(1) != 0) gaps.Add(parent);
                }
            transaction.Commit();
            return new(entries.ToArray(), header.RefreshedUtc, gaps.Order(Paths).ToArray());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException
            or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read product data observations.", ex);
        }
    }
}

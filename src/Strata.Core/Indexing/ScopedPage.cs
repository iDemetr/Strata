using CORE.Library;
using CORE.Plugins.Monitoring;
using System.Text.Json.Serialization;

namespace CORE.Indexing;

[JsonConverter(typeof(JsonStringEnumConverter<IndexFreshness>))]
public enum IndexFreshness { All, Fresh, Stale }

public sealed record ScopedRelationship(string Kind, string Target, string Source, string Status);
public sealed record ScopedPageEntry(string Path, bool IsDirectory, string Role, long? SizeBytes,
    bool Stale, DateTimeOffset LastSeenUtc, ExecutableMetadata? Pe, string? ShortcutTarget,
    ShortcutConflict? ShortcutConflict, ScopedRelationship[] Relationships)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MetadataOutcome { get; init; }
}
public sealed record ScopedPageReport(string Scope, bool CoveredByRoot, DateTimeOffset RefreshedUtc,
    ScopedPageEntry[] Entries, long Total, int Offset, int Limit, bool Truncated, IndexIssue[] Issues, string[] PathGaps, bool GapsTruncated, long StaleEntries, bool ScopeObserved)
{
    public IndexFreshness Freshness { get; init; }
    public string Coverage { get; init; } = "Unknown";
    public MonitorGap[] MonitorGaps { get; init; } = [];
}

public static partial class PathIndex
{
    /// <summary>Read saved observations only. No indexed path or shortcut target is opened.</summary>
    public static ScopedPageReport ScopedPage(string indexPath, string scope, string? query = null,
        int limit = 100, int offset = 0, IndexFreshness freshness = IndexFreshness.All)
    {
        if (!Enum.IsDefined(freshness)) throw new ArgumentOutOfRangeException(nameof(freshness));
        try { return ReadPage(indexPath, scope, query, limit, offset, freshness); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException
            or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read the scoped index.", ex);
        }
    }

    private static ScopedPageReport ReadPage(string indexPath, string scope, string? query, int limit, int offset,
        IndexFreshness freshness)
    {
        if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical scope.");
        if (limit is < 1 or > 1000 || offset < 0) throw new ArgumentOutOfRangeException(nameof(limit));
        indexPath = Full(indexPath);
        if (!IsDatabase(indexPath))
            return ScopedPage(Decode(File.ReadAllBytes(indexPath)), scope, query, limit, offset, freshness);
        using var connection = OpenIndexDatabase(indexPath, false);
        using var transaction = connection.BeginTransaction(deferred: true);
        CheckDatabaseSchema(connection, transaction);
        var header = ReadHeader(connection, transaction).Document;
        scope = ResolveSavedScope(header, scope);
        var prefix = Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar;
        var upper = prefix[..^1] + (char)(Path.DirectorySeparatorChar + 1);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$lower", prefix);
        command.Parameters.AddWithValue("$upper", upper);
        command.Parameters.AddWithValue("$query", query ?? "");
        const string range = "(Path=$scope OR (Path >= $lower AND Path < $upper))";
        // Count stale observations across the entire scope, independent of the page filter.
        var filter = freshness switch
        {
            IndexFreshness.Fresh => " AND Stale=0",
            IndexFreshness.Stale => " AND Stale=1",
            _ => ""
        };
        if (query != null) filter += " AND strata_contains(Path,$query)=1";
        var matches = filter.Length == 0 ? "COUNT(*)" : $"COUNT(CASE WHEN 1=1{filter} THEN 1 END)";
        command.CommandText = $"SELECT COALESCE(SUM(Stale),0), {matches}, COUNT(CASE WHEN Stale NOT IN (0,1) THEN 1 END) FROM Entries WHERE {range}";
        long stale, total;
        bool seen;
        using (var count = command.ExecuteReader())
        {
            count.Read();
            if (count.GetInt64(2) != 0) throw new InvalidDataException("Invalid entry freshness.");
            stale = count.GetInt64(0);
            total = count.GetInt64(1);
        }
        bool Exists(string path)
        {
            using var lookup = connection.CreateCommand();
            lookup.Transaction = transaction;
            lookup.CommandText = "SELECT EXISTS(SELECT 1 FROM Entries WHERE Path=$path)";
            lookup.Parameters.AddWithValue("$path", path);
            return (long)lookup.ExecuteScalar()! != 0;
        }
        seen = Exists(scope);
        var missingRoots = header.Roots.Where(r => Within(r, scope) && !Paths.Equals(r, scope) && !Exists(r)).ToArray();
        command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE {range}{filter} ORDER BY Path LIMIT $limit OFFSET $offset";
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);
        var entries = new List<IndexEntry>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) entries.Add(ReadEntry(reader));
        var report = Page(header, entries, scope, null, limit, 0, freshness, seen, missingRoots);
        transaction.Commit();
        return report with { Total = total, Offset = offset, Truncated = total > (long)offset + entries.Count,
            StaleEntries = stale, ScopeObserved = seen,
        };
    }
    public static ScopedPageReport ScopedPage(PathIndexDocument index, string scope, string? query = null,
        int limit = 100, int offset = 0, IndexFreshness freshness = IndexFreshness.All)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (!Enum.IsDefined(freshness)) throw new ArgumentOutOfRangeException(nameof(freshness));
        if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical scope.");
        Validate(index);
        scope = ResolveSavedScope(index, scope);
        return Page(index, index.Entries.Where(e => Within(e.Path, scope)).OrderBy(e => e.Path, Paths),
            scope, query, limit, offset, freshness);
    }

    private static ScopedPageReport Page(PathIndexDocument header, IEnumerable<IndexEntry> entries,
        string scope, string? query, int limit, int offset, IndexFreshness freshness,
        bool? scopeObserved = null, string[]? missingRoots = null)
    {
        if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical scope.");
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        var roots = header.Roots.OrderByDescending(r => r.Length).ToArray();
        var rootSet = roots.ToHashSet(Paths);
        var allIssues = header.Issues.Where(i => IntersectsScope(i.Path, scope))
            .OrderBy(i => i.Path, Paths).ThenBy(i => i.Reason, StringComparer.Ordinal).ToArray();
        var issues = allIssues.Take(1000).ToArray();
        var gaps = new SortedSet<string>(allIssues.Select(i => i.Path), Paths);
        var gapsTruncated = false;
        void Gap(string path) { gaps.Add(path); if (gaps.Count > 1000) { gaps.Remove(gaps.Max!); gapsTruncated = true; } }
        while (gaps.Count > 1000) { gaps.Remove(gaps.Max!); gapsTruncated = true; }
        var page = new List<ScopedPageEntry>();
        long total = 0;
        var seenScope = false;
        var observedRoots = new HashSet<string>(Paths);
        long stale = 0;
        foreach (var e in entries)
        {
            ValidateScopedEntry(e, roots);
            if (!Within(e.Path, scope)) continue;
            if (Paths.Equals(e.Path, scope)) seenScope = true;
            if (rootSet.Contains(e.Path)) observedRoots.Add(e.Path);
            if (e.Stale) stale++;
            if (freshness != IndexFreshness.All && e.Stale != (freshness == IndexFreshness.Stale)) continue;
            if (query != null && !e.Path.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (total++ < offset || page.Count >= limit) continue;
            var links = new List<ScopedRelationship>();
            if (e.Metadata?.ShortcutTarget is { } target)
                links.Add(new("ShortcutTarget", target, "SavedShortcutMetadata", e.Stale ? "Stale" : "UnverifiedTarget"));
            if (e.Metadata?.Conflict is { } conflict)
            {
                links.Add(new("ShortcutTarget", conflict.LinkInfoPath, "LinkInfo", "Conflicting"));
                links.Add(new("ShortcutTarget", conflict.RelativePathCandidate, "RelativePath", "Conflicting"));
            }
            page.Add(new(e.Path, e.IsDirectory, e.IsDirectory ? "Directory" : StorageRoles.Classify(e.Path),
                e.SizeBytes, e.Stale, e.LastSeenUtc, e.Metadata?.Pe, e.Metadata?.ShortcutTarget,
                e.Metadata?.Conflict, links.ToArray())
            {
                MetadataOutcome = MetadataOutcomeFor(e, Path.GetExtension(e.Path.AsSpan()))?.ToString()
            });
        }
        seenScope = scopeObserved ?? seenScope;
        if (missingRoots != null)
            foreach (var root in missingRoots) Gap(root);
        else
        {
            foreach (var root in roots.Where(r => Within(r, scope) && !Paths.Equals(r, scope) && !observedRoots.Contains(r))) Gap(root);
        }
        if (!seenScope) Gap(scope);
        return new(scope, roots.Any(r => Within(scope, r)), header.RefreshedUtc, page.ToArray(),
            total, offset, limit, total > (long)offset + page.Count, issues, gaps.ToArray(), gapsTruncated || allIssues.Length > issues.Length, stale, seenScope)
        {
            Freshness = freshness, Coverage = ScopeCoverage(header, scope),
            MonitorGaps = (header.MonitorGaps ?? []).Where(g => IntersectsScope(g.Root, scope)).ToArray()
        };
    }

    /// <summary>Materialize only the requested subtree for existing library and storage projections.</summary>
    private static PathIndexDocument ScopedDocument(string indexPath, string scope)
    {
        return ReadScoped(indexPath, scope, (header, entries, resolved) =>
        {
            var roots = header.Roots.OrderByDescending(r => r.Length).ToArray();
            return header with
            {
                Entries = entries.Select(e => { ValidateScopedEntry(e, roots); return e; }).ToArray(),
                Issues = header.Issues.Where(i => Within(i.Path, resolved!) || Within(resolved!, i.Path)).ToArray()
            };
        }, resolveScope: false);
    }
    public static InstallationIndexSearch SearchInstallation(string indexPath, string scope, string query, IndexSearchMode mode)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(scope));
        return ReadScoped(indexPath, normalized, (header, entries, resolved) =>
            SearchScopedEntries(header, entries, resolved!, query, mode));
    }

    internal static InstallationIndexSearch SearchScopedEntries(PathIndexDocument header, IEnumerable<IndexEntry> entries,
        string scope, string query, IndexSearchMode mode)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var roots = header.Roots.OrderByDescending(r => r.Length).ToArray();
        var issues = header.Issues.Where(i => IntersectsScope(i.Path, scope)).ToArray();
        var missing = roots.Where(r => Within(r, scope)).ToHashSet(Paths);
        missing.Add(scope);
        long stale = 0;
        var matches = new List<IndexEntry>();
        foreach (var e in entries)
        {
            if (!Within(e.Path, scope)) continue;
            ValidateScopedEntry(e, roots);
            if (missing.Count != 0) missing.Remove(e.Path);
            if (e.Stale) stale++;
            var value = mode == IndexSearchMode.Path ? e.Path.AsSpan() :
                Path.GetFileName(Path.TrimEndingDirectorySeparator(e.Path.AsSpan()));
            if (value.Contains(query, StringComparison.OrdinalIgnoreCase)) matches.Add(e);
        }
        var observed = !missing.Contains(scope);
        missing.UnionWith(issues.Select(i => i.Path));
        var coverage = ScopeCoverage(header, scope);
        return new(scope, coverage == "WithinSelectedRoot", matches.OrderBy(e => e.Path, Paths).ToArray(), issues)
        {
            Coverage = coverage, RefreshedUtc = header.RefreshedUtc, StaleEntries = stale,
            ScopeObserved = observed, PathGaps = missing.Order(Paths).ToArray(),
            MonitorGaps = (header.MonitorGaps ?? []).Where(g => IntersectsScope(g.Root, scope)).ToArray()
        };
    }

    public static StorageMapReport ScopedStorageMap(string indexPath, string scope)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(scope));
        return ReadScoped(indexPath, normalized, (header, entries, resolved) =>
        {
            var roots = header.Roots.OrderByDescending(r => r.Length).ToArray();
            var document = header with
            {
                Entries = entries.Select(e => { ValidateScopedEntry(e, roots); return e; }).ToArray(),
                Issues = header.Issues.Where(i => Within(i.Path, resolved!) || Within(resolved!, i.Path)).ToArray()
            };
            return StorageMap.BuildResolved(document, resolved);
        });
    }
}

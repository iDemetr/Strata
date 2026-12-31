namespace CORE.Indexing;

public sealed record UnknownCounts(long Files, long KnownBytes, long UnknownSizeFiles);
public sealed record UnknownTotals(UnknownCounts Fresh, UnknownCounts Stale);
public sealed record UnknownBucket(string Path, bool Direct, UnknownTotals Totals);
public sealed record UnknownStorageReport(string RequestedPath, string Scope, int Limit,
    UnknownBucket[] Buckets, UnknownTotals Totals, UnknownTotals Omitted, int OmittedBuckets,
    IndexIssue[] Issues, string[] PathGaps, DateTimeOffset RefreshedUtc)
{
    public string? ResolvedPath { get; init; }
}

public static partial class PathIndex
{
    private sealed class UnknownCounter
    {
        private long files, bytes, unknown;

        public void Add(IndexEntry entry)
        {
            checked
            {
                files++;
                if (entry.SizeBytes is { } size) bytes += size;
                else unknown++;
            }
        }

        public UnknownCounts Snapshot() => new(files, bytes, unknown);
    }

    private sealed class UnknownAccumulator
    {
        private readonly UnknownCounter fresh = new(), stale = new();
        public void Add(IndexEntry entry) => (entry.Stale ? stale : fresh).Add(entry);
        public UnknownTotals Snapshot() => new(fresh.Snapshot(), stale.Snapshot());
    }

    /// <summary>Summarize unknown file roles in a saved snapshot without opening indexed paths.</summary>
    public static UnknownStorageReport UnknownStorage(PathIndexDocument index, string scope, int limit)
    {
        ArgumentNullException.ThrowIfNull(index);
        ValidateUnknownScope(scope, limit);
        Validate(index);
        var resolved = ResolveSavedScope(index, scope);
        return MeasureUnknown(index, index.Entries.Where(e => Within(e.Path, resolved)), resolved, limit) with
        { RequestedPath = scope, ResolvedPath = resolved != scope ? resolved : null };
    }

    /// <summary>Stream a scoped saved snapshot. Legacy JSON is decoded in memory.</summary>
    public static UnknownStorageReport UnknownStorage(string indexPath, string scope, int limit)
    {
        ValidateUnknownScope(scope, limit);
        return ReadScoped(indexPath, scope, (header, entries, resolved) => MeasureUnknown(header, entries, resolved!, limit) with
        { RequestedPath = scope, ResolvedPath = resolved != scope ? resolved : null });
    }

    private static void ValidateUnknownScope(string scope, int limit)
    {
        if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical scope.", nameof(scope));
        if (limit <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
    }

    private static UnknownStorageReport MeasureUnknown(PathIndexDocument header, IEnumerable<IndexEntry> entries,
        string scope, int limit)
    {
        var roots = header.Roots.OrderByDescending(r => r.Length).ThenBy(r => r, Paths).ToArray();
        var issues = header.Issues.Where(i => Within(i.Path, scope) || Within(scope, i.Path))
            .OrderBy(i => i.Path, Paths).ThenBy(i => i.Path, StringComparer.Ordinal)
            .ThenBy(i => i.Reason, StringComparer.Ordinal).ToArray();
        var gaps = issues.Select(i => i.Path).ToHashSet(Paths);
        var groups = new Dictionary<string, (string Path, UnknownAccumulator Counts)>(Paths);
        var total = new UnknownAccumulator();
        var seenRoots = new HashSet<string>(Paths);
        var scopeSeen = false;
        var prefix = Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar;
        foreach (var entry in entries)
        {
            ValidateScopedEntry(entry, roots);
            if (!Within(entry.Path, scope)) continue;
            if (roots.Contains(entry.Path, Paths)) seenRoots.Add(entry.Path);
            if (Paths.Equals(entry.Path, scope))
            {
                if (!entry.IsDirectory) throw new ArgumentException("The selected scope is an observed file.", nameof(scope));
                scopeSeen = true;
            }
            if (entry.IsDirectory || StorageRoles.Classify(entry.Path) != "Unknown") continue;
            var relative = entry.Path[prefix.Length..];
            var separator = relative.IndexOf(Path.DirectorySeparatorChar);
            var bucket = separator < 0 ? scope : prefix + relative[..separator];
            if (!groups.TryGetValue(bucket, out var group))
                groups.Add(bucket, group = (bucket, new()));
            else if (StringComparer.Ordinal.Compare(bucket, group.Path) < 0)
                groups[bucket] = group = (bucket, group.Counts);
            group.Counts.Add(entry);
            total.Add(entry);
        }
        if (!scopeSeen) gaps.Add(scope);
        foreach (var root in roots)
            if (Within(root, scope) && !seenRoots.Contains(root)) gaps.Add(root);
        var ranked = groups.Values.Select(g => new UnknownBucket(g.Path, Paths.Equals(g.Path, scope), g.Counts.Snapshot()))
            .OrderByDescending(b => b.Totals.Fresh.KnownBytes).ThenBy(b => b.Path, Paths)
            .ThenBy(b => b.Path, StringComparer.Ordinal).ToArray();
        // Omitted totals are derived from the same disjoint counters as the returned buckets.
        var omittedTotals = SumUnknown(ranked.Skip(limit).Select(b => b.Totals));
        var coverage = roots.Any(r => Within(scope, r)) ? "WithinSelectedRoot" :
            roots.Any(r => Within(r, scope)) ? "Partial" : "OutsideSelectedRoots";
        return new(scope, coverage, limit, ranked.Take(limit).ToArray(), total.Snapshot(), omittedTotals,
            Math.Max(0, ranked.Length - limit), issues, gaps.Order(Paths).ThenBy(p => p, StringComparer.Ordinal).ToArray(),
            header.RefreshedUtc);
    }

    private static UnknownTotals SumUnknown(IEnumerable<UnknownTotals> totals)
    {
        var fresh = new UnknownCounts(0, 0, 0);
        var stale = new UnknownCounts(0, 0, 0);
        static UnknownCounts Add(UnknownCounts a, UnknownCounts b) => checked(new(
            a.Files + b.Files, a.KnownBytes + b.KnownBytes, a.UnknownSizeFiles + b.UnknownSizeFiles));
        foreach (var item in totals)
        {
            fresh = Add(fresh, item.Fresh);
            stale = Add(stale, item.Stale);
        }
        return new(fresh, stale);
    }
}

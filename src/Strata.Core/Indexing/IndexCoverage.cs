using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CORE.Indexing;

public sealed record CoverageCounts(long Files, long Directories, long KnownBytes, long UnknownSizeFiles,
    long ExeFiles, long PeMetadataFiles, long ShortcutFiles, long ShortcutTargets);
public sealed record MetadataCounts(long ExeCollected, long ExeMissing, long PeUnavailable, long PeEmpty,
    long ExeChangedDuringRead, long ShortcutCollected, long ShortcutMissing, long ShortcutUnavailable,
    long ShortcutUnsupported, long ShortcutTooLarge, long ShortcutChangedDuringRead, long ShortcutConflict)
{
    public long ExeNotRequested { get; init; }
    public long ShortcutNotRequested { get; init; }
    public long ExeInvalidated { get; init; }
    public long ShortcutInvalidated { get; init; }
}
public sealed record MetadataCoverage(MetadataCounts Fresh, MetadataCounts Stale);
public sealed record CoverageRole(string Role, CoverageCounts Fresh, CoverageCounts Stale)
{
    public MetadataCoverage? Metadata { get; init; }
}
public sealed record CoverageTotals(CoverageCounts Fresh, CoverageCounts Stale,
    long EnumeratedDirectories, CoverageRole[] Roles)
{
    public MetadataCoverage? Metadata { get; init; }
}
public sealed record CoverageRoot(string Root, string Scope, CoverageTotals Totals);
public sealed record CoverageJournal(bool Configured, string[] Roots, TimeSpan? Retention, string Monitoring);
public sealed record IndexCoverageReport(string? RequestedPath, string Scope, bool AllVolumes,
    DateTimeOffset RefreshedUtc, CoverageTotals Totals, CoverageRoot[] Roots,
    IndexIssue[] Issues, string[] PathGaps, CoverageJournal Journal)
{
    public string? ResolvedPath { get; init; }
    public VolumeTopology? Topology { get; init; }
    public CORE.Plugins.Monitoring.MonitorGap[] MonitorGaps { get; init; } = [];
    public DateTimeOffset? MonitorCheckpointUtc { get; init; }
}

public static partial class PathIndex
{
    // Missing is reserved for snapshots without an explicit absence reason.
    private enum MetadataOutcome
    {
        ExeCollected, ExeMissing, PeUnavailable, PeEmpty, ExeChangedDuringRead,
        ShortcutCollected, ShortcutMissing, ShortcutUnavailable, ShortcutUnsupported,
        ShortcutTooLarge, ShortcutChangedDuringRead, ShortcutConflict,
        ExeNotRequested, ShortcutNotRequested, ExeInvalidated, ShortcutInvalidated
    }

    private static MetadataOutcome? MetadataOutcomeFor(IndexEntry entry, ReadOnlySpan<char> extension)
    {
        if (entry.IsDirectory) return null;
        if (entry.MissingMetadata != MetadataAbsence.Unknown)
        {
            var exe = extension.Equals(".exe", StringComparison.OrdinalIgnoreCase);
            return entry.MissingMetadata == MetadataAbsence.Invalidated
                ? (exe ? MetadataOutcome.ExeInvalidated : MetadataOutcome.ShortcutInvalidated)
                : (exe ? MetadataOutcome.ExeNotRequested : MetadataOutcome.ShortcutNotRequested);
        }
        var metadata = entry.Metadata;
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return metadata == null ? MetadataOutcome.ExeMissing : metadata.Pe != null ? MetadataOutcome.ExeCollected : metadata.Issue switch
            {
                "PeUnavailable" => MetadataOutcome.PeUnavailable, "PeEmpty" => MetadataOutcome.PeEmpty,
                "ChangedDuringRead" => MetadataOutcome.ExeChangedDuringRead,
                _ => throw new InvalidDataException("Invalid executable metadata.")
            };
        if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            return metadata == null ? MetadataOutcome.ShortcutMissing : metadata.ShortcutTarget != null ? MetadataOutcome.ShortcutCollected : metadata.Issue switch
            {
                "ShortcutUnavailable" => MetadataOutcome.ShortcutUnavailable,
                "ShortcutUnsupported" => MetadataOutcome.ShortcutUnsupported,
                "ShortcutTooLarge" => MetadataOutcome.ShortcutTooLarge,
                "ChangedDuringRead" => MetadataOutcome.ShortcutChangedDuringRead,
                "ShortcutConflict" => MetadataOutcome.ShortcutConflict,
                _ => throw new InvalidDataException("Invalid shortcut metadata.")
            };
        return null;
    }

    private sealed class MetadataCounter
    {
        private readonly long[] counts = new long[Enum.GetValues<MetadataOutcome>().Length];
        public void Add(MetadataOutcome? outcome)
        {
            if (outcome is { } value) checked { counts[(int)value]++; }
        }
        private long Count(MetadataOutcome outcome) => counts[(int)outcome];
        public MetadataCounts Snapshot() => new(Count(MetadataOutcome.ExeCollected), Count(MetadataOutcome.ExeMissing),
            Count(MetadataOutcome.PeUnavailable), Count(MetadataOutcome.PeEmpty), Count(MetadataOutcome.ExeChangedDuringRead),
            Count(MetadataOutcome.ShortcutCollected), Count(MetadataOutcome.ShortcutMissing),
            Count(MetadataOutcome.ShortcutUnavailable), Count(MetadataOutcome.ShortcutUnsupported),
            Count(MetadataOutcome.ShortcutTooLarge), Count(MetadataOutcome.ShortcutChangedDuringRead),
            Count(MetadataOutcome.ShortcutConflict))
        {
            ExeNotRequested = Count(MetadataOutcome.ExeNotRequested),
            ShortcutNotRequested = Count(MetadataOutcome.ShortcutNotRequested),
            ExeInvalidated = Count(MetadataOutcome.ExeInvalidated),
            ShortcutInvalidated = Count(MetadataOutcome.ShortcutInvalidated)
        };
    }

    private sealed class CoverageCounter
    {
        private long files, directories, bytes, unknown, exe, pe, shortcuts, targets;
        public void Add(IndexEntry entry, ReadOnlySpan<char> extension)
        {
            checked
            {
                if (entry.IsDirectory) { directories++; return; }
                files++;
                if (entry.SizeBytes is { } size) bytes += size; else unknown++;
                if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    exe++;
                    if (entry.Metadata?.Pe != null) pe++;
                }
                if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    shortcuts++;
                    if (entry.Metadata?.ShortcutTarget != null) targets++;
                }
            }
        }
        public CoverageCounts Snapshot() => new(files, directories, bytes, unknown, exe, pe, shortcuts, targets);
    }

    private sealed class CoverageAccumulator
    {
        private readonly CoverageCounter fresh = new(), stale = new();
        private readonly MetadataCounter freshMetadata = new(), staleMetadata = new();
        private readonly Dictionary<string, (CoverageCounter Fresh, CoverageCounter Stale,
            MetadataCounter FreshMetadata, MetadataCounter StaleMetadata)> roles = new(Paths);
        public long Enumerated;
        public void Add(IndexEntry entry, bool enumerated, string? role, ReadOnlySpan<char> extension, MetadataOutcome? outcome)
        {
            (entry.Stale ? stale : fresh).Add(entry, extension);
            (entry.Stale ? staleMetadata : freshMetadata).Add(outcome);
            if (enumerated) checked { Enumerated++; }
            if (!entry.IsDirectory)
            {
                if (!roles.TryGetValue(role!, out var pair)) roles.Add(role!, pair = (new(), new(), new(), new()));
                (entry.Stale ? pair.Stale : pair.Fresh).Add(entry, extension);
                (entry.Stale ? pair.StaleMetadata : pair.FreshMetadata).Add(outcome);
            }
        }
        public CoverageTotals Snapshot() => new(fresh.Snapshot(), stale.Snapshot(), Enumerated,
            roles.OrderBy(p => p.Key, Paths).Select(p => new CoverageRole(p.Key, p.Value.Fresh.Snapshot(),
                p.Value.Stale.Snapshot()) { Metadata = new(p.Value.FreshMetadata.Snapshot(), p.Value.StaleMetadata.Snapshot()) }).ToArray())
        { Metadata = new(freshMetadata.Snapshot(), staleMetadata.Snapshot()) };
    }

    /// <summary>Report saved observations only. Paths in the index are never opened.</summary>
    public static IndexCoverageReport Coverage(PathIndexDocument index, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        Validate(index);
        var resolved = scope == null ? null : ResolveSavedScope(index, scope);
        return MeasureCoverage(index, index.Entries, resolved) with
        { RequestedPath = scope, ResolvedPath = resolved != scope ? resolved : null };
    }

    /// <summary>Stream a read-only database snapshot. Legacy JSON is decoded in memory.</summary>
    public static IndexCoverageReport Coverage(string indexPath, string? scope = null)
    {
        return ReadScoped(indexPath, scope, (header, entries, resolved) => MeasureCoverage(header, entries, resolved) with
        { RequestedPath = scope, ResolvedPath = resolved != scope ? resolved : null });
    }

    // The callback must consume the sequence before returning. The database and
    // transaction remain open throughout aggregation.
    private static T ReadScoped<T>(string indexPath, string? scope,
        Func<PathIndexDocument, IEnumerable<IndexEntry>, string?, T> measure, bool resolveScope = true)
    {
        if (scope != null && !Canonical(scope))
            throw new ArgumentException("Select an absolute canonical scope.", nameof(scope));
        indexPath = Full(indexPath);
        if (!IsDatabase(indexPath))
        {
            var legacy = Decode(File.ReadAllBytes(indexPath));
            var resolved = scope == null || !resolveScope ? scope : ResolveSavedScope(legacy, scope);
            return measure(legacy, resolved == null ? legacy.Entries : legacy.Entries.Where(e => Within(e.Path, resolved)), resolved);
        }
        try
        {
            using var connection = OpenIndexDatabase(indexPath, false);
            using var transaction = connection.BeginTransaction(deferred: true);
            CheckDatabaseSchema(connection, transaction);
            var header = ReadHeader(connection, transaction).Document;
            var resolved = scope == null || !resolveScope ? scope : ResolveSavedScope(header, scope);
            if (resolved != null && !header.Roots.Any(r => Within(resolved, r) || Within(r, resolved)))
            {
                var outside = measure(header, [], resolved);
                transaction.Commit();
                return outside;
            }
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (resolved == null) command.CommandText = $"SELECT {EntryColumns} FROM Entries ORDER BY Path";
            else
            {
                var prefix = Path.EndsInDirectorySeparator(resolved) ? resolved : resolved + Path.DirectorySeparatorChar;
                var upper = prefix[..^1] + (char)(Path.DirectorySeparatorChar + 1);
                command.CommandText = $"SELECT {EntryColumns} FROM Entries WHERE Path=$scope OR (Path >= $lower AND Path < $upper) ORDER BY Path";
                command.Parameters.AddWithValue("$scope", resolved);
                command.Parameters.AddWithValue("$lower", prefix);
                command.Parameters.AddWithValue("$upper", upper);
            }
            using var reader = command.ExecuteReader();
            IEnumerable<IndexEntry> ReadEntries()
            {
                while (reader.Read()) yield return ReadEntry(reader);
            }
            var report = measure(header, ReadEntries(), resolved);
            reader.Close();
            transaction.Commit();
            return report;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read the scoped index.", ex);
        }
    }

    private static string ScopeCoverage(PathIndexDocument header, string? scope) =>
        scope == null ? (header.Topology != null && header.AllVolumes ? "AllVolumes" : "SelectedRoots") :
        header.Roots.Any(r => Within(scope, r)) ? "WithinSelectedRoot" :
        header.Roots.Any(r => Within(r, scope)) ? "Partial" : "OutsideSelectedRoots";

    private static bool IntersectsScope(string path, string? scope) =>
        scope == null || Within(path, scope) || Within(scope, path);

    private static IndexCoverageReport MeasureCoverage(PathIndexDocument header, IEnumerable<IndexEntry> entries,
        string? scope)
    {
        if (scope != null && !Canonical(scope))
            throw new ArgumentException("Select an absolute canonical scope.", nameof(scope));
        var selected = header.Roots.OrderByDescending(r => r.Length).ThenBy(r => r, Paths).ToArray();
        var intersecting = selected.Where(r => IntersectsScope(r, scope)).ToArray();
        var accumulators = intersecting.ToDictionary(r => r, _ => new CoverageAccumulator(), Paths);
        var total = new CoverageAccumulator();
        var issues = header.Issues.Where(i => IntersectsScope(i.Path, scope))
            .OrderBy(i => i.Path, Paths).ThenBy(i => i.Reason, StringComparer.Ordinal).ToArray();
        var failed = header.Issues.Select(i => i.Path).ToHashSet(Paths);
        var gaps = issues.Select(i => i.Path).ToHashSet(Paths);
        var seenRoots = new HashSet<string>(Paths);
        var scopeSeen = false;
        foreach (var entry in entries)
        {
            var owner = ValidateScopedEntry(entry, selected);
            if (scope != null && !Within(entry.Path, scope)) continue;
            if (scope != null && Paths.Equals(entry.Path, scope)) scopeSeen = true;
            if (Paths.Equals(entry.Path, owner)) seenRoots.Add(owner);
            // A directory observed in its parent is not necessarily readable itself.
            var enumerated = entry.IsDirectory && !entry.Stale && !failed.Contains(entry.Path);
            var role = entry.IsDirectory ? null : StorageRoles.Classify(entry.Path);
            var extension = Path.GetExtension(entry.Path.AsSpan());
            var outcome = MetadataOutcomeFor(entry, extension);
            total.Add(entry, enumerated, role, extension, outcome);
            accumulators[owner].Add(entry, enumerated, role, extension, outcome);
        }
        foreach (var root in intersecting)
            if ((scope == null || Within(root, scope)) && !seenRoots.Contains(root)) gaps.Add(root);
        var coverage = ScopeCoverage(header, scope);
        if (scope != null && !scopeSeen) gaps.Add(scope);
        var roots = intersecting.OrderBy(r => r, Paths).Select(r => new CoverageRoot(r,
            scope != null && Within(scope, r) ? scope : r, accumulators[r].Snapshot())).ToArray();
        var journal = header.Journal;
        return new(scope, coverage, header.AllVolumes, header.RefreshedUtc, total.Snapshot(), roots, issues,
            gaps.Order(Paths).ToArray(), new(journal != null, journal?.Roots ?? [], journal?.Retention, "NotAssessed"))
        { Topology = header.Topology, MonitorCheckpointUtc = header.MonitorCheckpointUtc,
            MonitorGaps = (header.MonitorGaps ?? []).Where(g => IntersectsScope(g.Root, scope)).ToArray() };
    }

    private static string ValidateScopedEntry(IndexEntry entry, string[] roots)
    {
        if (!Canonical(entry.Path) || entry.LastSeenUtc == default || entry.SizeBytes is < 0 ||
            entry.IsDirectory && (entry.SizeBytes != null || entry.Metadata != null) ||
            !entry.ValidMetadata())
            throw new InvalidDataException("Invalid index entry.");
        return roots.FirstOrDefault(r => Within(entry.Path, r))
            ?? throw new InvalidDataException("Index entry outside selected roots.");
    }
}

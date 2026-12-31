namespace CORE.Indexing;

public enum IndexSearchMode { Name, Path }
public enum MetadataAbsence { Unknown, NotRequested, Invalidated }
public sealed record IndexEntry(string Path, bool IsDirectory, DateTimeOffset? LastWriteUtc,
    DateTimeOffset LastSeenUtc, bool Stale, long? SizeBytes = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IndexMetadata? Metadata
    {
        get;
        init
        {
            field = value;
            if (value != null) MissingMetadata = MetadataAbsence.Unknown;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public MetadataAbsence MissingMetadata { get; init; }

    internal static MetadataAbsence ListingOutcome(string path, bool directory, IndexEntry? previous = null)
    {
        if (directory || !(path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))) return MetadataAbsence.Unknown;
        return previous?.Metadata != null || previous?.MissingMetadata == MetadataAbsence.Invalidated
            ? MetadataAbsence.Invalidated : MetadataAbsence.NotRequested;
    }

    internal IndexEntry WithoutMetadata(string path) => this with
    {
        Path = path, Metadata = null, MissingMetadata = ListingOutcome(path, IsDirectory, this)
    };

    internal bool ValidMetadata() => MissingMetadata == MetadataAbsence.Unknown
        ? IndexMetadata.Valid(Path, Metadata)
        : Metadata == null && Enum.IsDefined(MissingMetadata) && ListingOutcome(Path, IsDirectory) != MetadataAbsence.Unknown;
}
public sealed record IndexNode(string Path, bool IsDirectory, DateTimeOffset? LastWriteUtc, bool IsRedirect = false,
    long? SizeBytes = null);
public sealed record IndexIssue(string Path, string Reason);
public sealed record PathIndexProgress(string Phase, long Directories, long Files, long Issues,
    long SavedEntries, TimeSpan Elapsed)
{
    public long LoadedEntries { get; init; }
}

internal sealed class IndexBuildProgress(Action<PathIndexProgress>? report, CancellationToken cancellation)
{
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private TimeSpan lastReport;
    private string phase = "walking";
    internal long Directories, Files, Issues, SavedEntries, LoadedEntries;
    internal void Check() => cancellation.ThrowIfCancellationRequested();
    internal void Phase(string next)
    {
        phase = next;
        Emit();
    }
    internal void Tick()
    {
        if (report != null && clock.Elapsed - lastReport >= TimeSpan.FromSeconds(1)) Emit();
    }
    internal void Loaded()
    {
        LoadedEntries++;
        if (LoadedEntries == 1) Emit();
        else Tick();
        Check();
    }
    internal void Saved()
    {
        SavedEntries++;
        if (SavedEntries == 1) Emit();
        else Tick();
    }
    private void Emit()
    {
        lastReport = clock.Elapsed;
        report?.Invoke(new(phase, Directories, Files, Issues, SavedEntries, lastReport) { LoadedEntries = LoadedEntries });
    }
}
public sealed record PathIndexDocument(int Version, string[] Roots, IndexEntry[] Entries,
    IndexIssue[] Issues, DateTimeOffset RefreshedUtc)
{
    public bool AllVolumes { get; init; }
    public VolumeTopology? Topology { get; init; }
    public CORE.Plugins.Monitoring.MonitorGap[]? MonitorGaps { get; init; }
    public DateTimeOffset? MonitorCheckpointUtc { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IndexJournalState? Journal { get; init; }
}

/// <summary>Returns a complete directory listing or throws if it cannot be read completely.</summary>
public interface IPathIndexSource
{
    IReadOnlyList<IndexNode> ReadDirectory(string path);
}

public interface IVolumeRootSource
{
    string[] GetRoots();
}

public static partial class PathIndex
{
    private const int Version = 1;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    /// <summary>Legacy root sources cannot establish volume identity across refreshes.</summary>
    public static PathIndexDocument BuildAllVolumes(IVolumeRootSource volumes, IPathIndexSource source,
        PathIndexDocument? previous = null, DateTimeOffset? now = null, string? excludedPath = null)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        var roots = volumes.GetRoots().Select(Full).Distinct(Paths).ToArray();
        var all = roots.Concat(previous is { AllVolumes: true } ? previous.Roots : [])
            .Distinct(Paths).ToArray();
        var missing = all.Where(r => !roots.Contains(r, Paths)).ToHashSet(Paths);
        return Build(all, new VolumeSource(source, missing), previous, now, excludedPath) with { AllVolumes = true };
    }

    /// <summary>Build from independently identified volumes. Mount aliases are traversed once.</summary>
    public static PathIndexDocument BuildAllVolumes(IVolumeTopologySource volumes, IPathIndexSource source,
        PathIndexDocument? previous = null, DateTimeOffset? now = null, string? excludedPath = null)
        => BuildAllVolumesCore(volumes, source, previous, now, excludedPath, new(null, default));

    private static PathIndexDocument BuildAllVolumesCore(IVolumeTopologySource volumes, IPathIndexSource source,
        PathIndexDocument? previous, DateTimeOffset? now, string? excludedPath, IndexBuildProgress progress)
    {
        progress.Check();
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(source);
        if (previous != null) Validate(previous);
        var timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        progress.Check();
        var observed = volumes.Enumerate(timestamp);
        progress.Check();
        var topology = VolumeTopology.Reconcile(observed, previous?.Topology, timestamp);
        if (previous is { Topology: null } && previous.Entries.Length > 0)
            throw new InvalidOperationException("The legacy index has no volume identities. Create a separate new database.");
        IndexEntry[] rebased = [];
        if (previous != null)
        {
            var rebaser = new VolumeTopology.Rebaser(previous.Topology, topology);
            HashSet<string>? unique = null;
            rebased = previous.Entries;
            var count = 0;
            for (var i = 0; i < previous.Entries.Length; i++)
            {
                progress.Check();
                var entry = previous.Entries[i];
                var mapped = rebaser.Rebase(entry) ?? throw new InvalidOperationException(
                    "A previous volume has no safe mount path. Create a separate new database to preserve this index.");
                if (unique == null)
                {
                    if (ReferenceEquals(mapped, entry))
                    {
                        count++;
                        continue;
                    }
                    // Validation established that the unchanged prefix has unique paths.
                    unique = new HashSet<string>(Paths);
                    for (var j = 0; j < i; j++) unique.Add(previous.Entries[j].Path);
                    rebased = new IndexEntry[previous.Entries.Length];
                    Array.Copy(previous.Entries, rebased, i);
                }
                if (unique.Add(mapped.Path)) rebased[count++] = mapped;
            }
            if (unique != null && count != rebased.Length) Array.Resize(ref rebased, count);
        }
        var roots = topology.Volumes.Where(v => v.Root != null).Select(v => v.Root!).Distinct(Paths).ToArray();
        if (roots.Length == 0 && previous?.Journal != null)
            throw new InvalidOperationException("Disable the journal before changing its indexed scope.");
        if (roots.Length == 0)
            return new(Version, [], [], [], timestamp) { AllVolumes = true, Topology = topology };
        // Rebase aliases only for the same volume identity. Never inherit a reused drive letter.
        if (previous?.Journal is { } journal && journal.Roots.Any(p =>
            !roots.Any(root => Within(p, root)) || !VolumeTopology.SameVolume(p, previous.Topology, topology)))
            throw new InvalidOperationException("Disable the journal before changing volume identity or scope.");
        var reusable = previous == null ? null : previous with
        {
            Roots = roots, AllVolumes = true, Topology = topology, Issues = [],
            Entries = rebased
        };
        var unavailable = topology.Volumes.Where(v => v.Root != null && !v.Available)
            .Select(v => v.Root!).ToHashSet(Paths);
        var availableMounts = topology.Volumes.SelectMany(v => v.Mounts).ToHashSet(Paths);
        var result = BuildCore(roots, new VolumeSource(source, unavailable), reusable, timestamp, excludedPath, availableMounts, progress);
        return result with { AllVolumes = true, Topology = topology };
    }

    private sealed class VolumeSource(IPathIndexSource source, HashSet<string> missing) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => missing.Contains(path)
            ? throw new DriveNotFoundException() : source.ReadDirectory(path);
    }
    /// <summary>Build from explicitly selected roots. Previous paths are never used as traversal inputs.</summary>
    public static PathIndexDocument Build(IEnumerable<string> roots, IPathIndexSource source,
        PathIndexDocument? previous = null, DateTimeOffset? now = null, string? excludedPath = null)
    {
        return BuildCore(roots, source, previous, now, excludedPath, null, new(null, default));
    }

    public static PathIndexDocument Build(IEnumerable<string> roots, IPathIndexSource source,
        PathIndexDocument? previous, DateTimeOffset? now, string? excludedPath,
        Action<PathIndexProgress>? report, CancellationToken cancellationToken)
        => BuildCore(roots, source, previous, now, excludedPath, null, new(report, cancellationToken));

    private static PathIndexDocument BuildCore(IEnumerable<string> roots, IPathIndexSource source,
        PathIndexDocument? previous, DateTimeOffset? now, string? excludedPath, HashSet<string>? mounts,
        IndexBuildProgress progress)
    {
        progress.Check();
        progress.Phase("walking");
        progress.Check();
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(source);
        var selected = roots.Select(Full).Distinct(Paths).Order(Paths).ToArray();
        if (selected.Length == 0) throw new ArgumentException("Select at least one root.");
        if (previous != null) Validate(previous, progress);
        var timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (previous?.Journal is { } journal && (timestamp < previous.RefreshedUtc ||
            journal.Roots.Any(p => !selected.Any(root => Within(p, root)))))
            throw new InvalidOperationException("Disable the journal before changing its indexed scope or moving time backwards.");
        var excluded = excludedPath == null ? null : Full(excludedPath);
        var entries = new Dictionary<string, IndexEntry>(Paths);
        var coverage = new Dictionary<string, bool>(Paths);
        var issues = new List<IndexIssue>();
        var pending = new PriorityQueue<string, (int Priority, long Order)>();
        long sequence = 0;
        var selectedSet = selected.ToHashSet(Paths);
        string[] priorities = mounts == null ? [] : selected.SelectMany(root =>
            CORE.Plugins.Configuration.PluginSettings.Current.Scan.PriorityFolders
                .Select(name => Path.Combine(root, name))).ToArray();
        void Enqueue(string path) => pending.Enqueue(path,
            (selectedSet.Contains(path) ? 0 : IsPriority(path, priorities) ? 1 : 2, sequence++));
        foreach (var root in selected) Enqueue(root);

        while (pending.TryDequeue(out var directory, out _))
        {
            progress.Check();
            if (coverage.ContainsKey(directory) || Excluded(directory, excluded)) continue;
            IReadOnlyList<IndexNode> children;
            try
            {
                children = source.ReadDirectory(directory);
            }
            catch (UnauthorizedAccessException)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "AccessDenied"));
                continue;
            }
            catch (DirectoryRedirectException)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "RedirectSkipped"));
                continue;
            }
            catch (DriveNotFoundException)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "VolumeUnavailable"));
                continue;
            }
            catch (DirectoryNotFoundException)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "DirectoryUnavailable"));
                continue;
            }
            catch (IOException)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "ReadFailed"));
                continue;
            }
            var childPaths = new HashSet<string>(Paths);
            var validListing = children != null;
            if (children != null)
                for (var i = 0; i < children.Count; i++)
                {
                    if ((i & 1023) == 0) { progress.Check(); progress.Tick(); }
                    var n = children[i];
                    if (n == null || !Canonical(n.Path) || !Paths.Equals(Path.GetDirectoryName(n.Path), directory) ||
                        n.SizeBytes is < 0 || n.IsDirectory && n.SizeBytes != null || !childPaths.Add(n.Path))
                    {
                        validListing = false;
                        break;
                    }
                }
            if (!validListing)
            {
                progress.Issues++; progress.Tick();
                coverage[directory] = false;
                issues.Add(new(directory, "ReadFailed"));
                continue;
            }
            coverage[directory] = true;
            progress.Directories++;
            if (!entries.ContainsKey(directory))
                entries[directory] = new(directory, true, null, timestamp, false);
            var nodeCount = 0;
            foreach (var node in children!)
            {
                progress.Check();
                if ((++nodeCount & 1023) == 0) progress.Tick();
                if (Excluded(node.Path, excluded)) continue;
                if (mounts?.Contains(node.Path) == true) continue;
                if (node.IsRedirect)
                {
                    progress.Issues++;
                    coverage[node.Path] = false;
                    issues.Add(new(node.Path, "RedirectSkipped"));
                    continue;
                }
                entries[node.Path] = new(node.Path, node.IsDirectory, node.LastWriteUtc, timestamp, false, node.SizeBytes)
                { MissingMetadata = IndexEntry.ListingOutcome(node.Path, node.IsDirectory) };
                if (!node.IsDirectory) progress.Files++;
                if (node.IsDirectory) Enqueue(node.Path);
            }
            progress.Tick();
        }

        progress.Check();
        progress.Phase("validating");
        // Preserve only entries whose most specific observed ancestor could not be read.
        // A successful listing supersedes stale descendants even if an outer root failed.
        foreach (var old in previous?.Entries ?? [])
        {
            progress.Check();
            progress.Tick();
            if (entries.TryGetValue(old.Path, out var current))
            {
                if (current.MissingMetadata == MetadataAbsence.NotRequested &&
                    (old.Metadata != null || old.MissingMetadata == MetadataAbsence.Invalidated))
                    entries[old.Path] = current with { MissingMetadata = MetadataAbsence.Invalidated };
                continue;
            }
            if (Excluded(old.Path, excluded) ||
                !selected.Any(root => Within(old.Path, root))) continue;
            var ancestor = old.Path;
            while (ancestor != null)
            {
                if (coverage.TryGetValue(ancestor, out var complete))
                {
                    if (!complete) entries.Add(old.Path, old with { Stale = true });
                    break;
                }
                ancestor = Path.GetDirectoryName(ancestor);
            }
        }
        return new(Version, selected, entries.Values.OrderBy(e => e.Path, Paths).ToArray(),
            issues.OrderBy(i => i.Path, Paths).ToArray(), timestamp) { Journal = Pruned(previous?.Journal, timestamp),
            MonitorGaps = previous?.MonitorGaps, MonitorCheckpointUtc = previous?.MonitorCheckpointUtc };
    }

    public static IndexEntry[] Search(PathIndexDocument index, string query, IndexSearchMode mode = IndexSearchMode.Name)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        return index.Entries.Where(e => (mode == IndexSearchMode.Path ? e.Path :
                Path.GetFileName(Path.TrimEndingDirectorySeparator(e.Path)))
            .Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Path, Paths).ToArray();
    }

    private static string Full(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool Canonical(string? path)
    {
        if (IsPlainLongTildePath(path)) return true;
        try { return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Paths.Equals(Full(path), path); }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }

    // Avoid Windows short-name expansion in GetFullPath for ordinary absolute
    // paths whose tilde components cannot be 8.3 names. Everything else uses Full.
    internal static bool IsPlainLongTildePath(string? path)
    {
        if (!OperatingSystem.IsWindows() || path == null || path.Length < 4 || path.Length >= 32767 ||
            path[0] is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z') ||
            path[1] != ':' || path[2] != '\\' || !path.Contains('~')) return false;
        var start = 3;
        var longTilde = false;
        while (start < path.Length)
        {
            var end = path.IndexOf('\\', start);
            if (end < 0) end = path.Length;
            if (end == start || path[end - 1] is '.' or ' ') return false;
            var dot = -1;
            var dots = 0;
            var tilde = false;
            for (var i = start; i < end; i++)
            {
                var c = path[i];
                if (c == '.') { if (dot < 0) dot = i; dots++; }
                else if (c == '~') tilde = true;
                else if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or ' '))
                    return false;
            }
            var baseLength = (dot < 0 ? end : dot) - start;
            if (baseLength == 0) return false;
            var baseName = path.AsSpan(start, baseLength);
            if (baseName[^1] == ' ') return false;
            if (baseName.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                baseName.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                baseName.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                baseName.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                baseLength == 4 && (baseName[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) ||
                baseName[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase)) && baseName[3] is >= '1' and <= '9')
                return false;
            if (tilde)
            {
                // A possible short name anywhere in the path requires the normal check.
                if (baseLength <= 8 && dots <= 1 && (dot < 0 || end - dot - 1 <= 3)) return false;
                longTilde = true;
            }
            if (end == path.Length) return longTilde;
            start = end + 1;
        }
        return false; // trailing separator
    }

    private static bool Within(string path, string root)
    {
        if (path.Length < root.Length || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        return path.Length == root.Length || Path.EndsInDirectorySeparator(root) ||
            path[root.Length] == Path.DirectorySeparatorChar;
    }

    private static bool IsPriority(string path, string[] priorities)
    {
        foreach (var root in priorities)
            if (Within(path, root)) return true;
        return false;
    }

    private static bool Excluded(string path, string? output)
    {
        if (output == null) return false;
        var extra = path.Length - output.Length;
        if (extra != 0 && extra != 4 && extra != 5 && extra != 8 && extra != 37) return false;
        if (!path.StartsWith(output, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = path.AsSpan(output.Length);
        return extra switch
        {
            0 => true,
            4 => suffix.Equals("-wal", StringComparison.OrdinalIgnoreCase) ||
                 suffix.Equals("-shm", StringComparison.OrdinalIgnoreCase),
            5 => suffix.Equals(".lock", StringComparison.OrdinalIgnoreCase),
            8 => suffix.Equals("-journal", StringComparison.OrdinalIgnoreCase),
            37 => suffix[0] == '.' && suffix[33..].Equals(".tmp", StringComparison.OrdinalIgnoreCase) &&
                  Guid.TryParseExact(suffix[1..33], "N", out _),
            _ => false
        };
    }

    private sealed class DirectoryRedirectException : IOException;
}

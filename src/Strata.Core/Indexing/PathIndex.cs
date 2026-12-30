namespace CORE.Indexing;

public enum IndexSearchMode { Name, Path }
public sealed record IndexEntry(string Path, bool IsDirectory, DateTimeOffset? LastWriteUtc,
    DateTimeOffset LastSeenUtc, bool Stale, long? SizeBytes = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IndexMetadata? Metadata { get; init; }
}
public sealed record IndexNode(string Path, bool IsDirectory, DateTimeOffset? LastWriteUtc, bool IsRedirect = false,
    long? SizeBytes = null);
public sealed record IndexIssue(string Path, string Reason);
public sealed record PathIndexDocument(int Version, string[] Roots, IndexEntry[] Entries,
    IndexIssue[] Issues, DateTimeOffset RefreshedUtc)
{
    public bool AllVolumes { get; init; }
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

    /// <summary>Retain disappeared volume roots as unavailable on subsequent all-volume builds.</summary>
    public static PathIndexDocument BuildAllVolumes(IVolumeRootSource volumes, IPathIndexSource source,
        PathIndexDocument? previous = null, DateTimeOffset? now = null, string? excludedPath = null)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        ArgumentNullException.ThrowIfNull(source);
        var current = volumes.GetRoots().Select(Full).ToHashSet(Paths);
        var roots = current.Concat(previous is { AllVolumes: true } ? previous.Roots : [])
            .Distinct(Paths).ToArray();
        var missing = roots.Where(root => !current.Contains(root)).ToHashSet(Paths);
        return Build(roots, new VolumeSource(source, missing), previous, now, excludedPath) with { AllVolumes = true };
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
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(source);
        var selected = roots.Select(Full).Distinct(Paths).Order(Paths).ToArray();
        if (selected.Length == 0) throw new ArgumentException("Select at least one root.");
        if (previous != null) Validate(previous);
        var timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (previous?.Journal is { } journal && (timestamp < previous.RefreshedUtc ||
            journal.Roots.Any(p => !selected.Any(root => Within(p, root)))))
            throw new InvalidOperationException("Disable the journal before changing its indexed scope or moving time backwards.");
        var excluded = excludedPath == null ? null : Full(excludedPath);
        var entries = new Dictionary<string, IndexEntry>(Paths);
        var coverage = new Dictionary<string, bool>(Paths);
        var issues = new List<IndexIssue>();
        var pending = new Queue<string>(selected);

        while (pending.TryDequeue(out var directory))
        {
            if (coverage.ContainsKey(directory) || Excluded(directory, excluded)) continue;
            IReadOnlyList<IndexNode> children;
            try
            {
                children = source.ReadDirectory(directory);
                if (children == null || children.Any(n => n == null || !Canonical(n.Path) ||
                    !Paths.Equals(Path.GetDirectoryName(n.Path), directory) || n.SizeBytes is < 0 ||
                    n.IsDirectory && n.SizeBytes != null) ||
                    children.Select(n => n.Path).Distinct(Paths).Count() != children.Count)
                    throw new IOException("Invalid directory listing.");
            }
            catch (UnauthorizedAccessException)
            {
                coverage[directory] = false;
                issues.Add(new(directory, "AccessDenied"));
                continue;
            }
            catch (DirectoryRedirectException)
            {
                coverage[directory] = false;
                issues.Add(new(directory, "RedirectSkipped"));
                continue;
            }
            catch (DriveNotFoundException)
            {
                coverage[directory] = false;
                issues.Add(new(directory, "VolumeUnavailable"));
                continue;
            }
            catch (DirectoryNotFoundException)
            {
                coverage[directory] = false;
                issues.Add(new(directory, "DirectoryUnavailable"));
                continue;
            }
            catch (IOException)
            {
                coverage[directory] = false;
                issues.Add(new(directory, "ReadFailed"));
                continue;
            }
            coverage[directory] = true;
            if (!entries.ContainsKey(directory))
                entries[directory] = new(directory, true, null, timestamp, false);
            foreach (var node in children)
            {
                if (Excluded(node.Path, excluded)) continue;
                if (node.IsRedirect)
                {
                    coverage[node.Path] = false;
                    issues.Add(new(node.Path, "RedirectSkipped"));
                    continue;
                }
                entries[node.Path] = new(node.Path, node.IsDirectory, node.LastWriteUtc, timestamp, false, node.SizeBytes);
                if (node.IsDirectory) pending.Enqueue(node.Path);
            }
        }

        // Preserve only entries whose most specific observed ancestor could not be read.
        // A successful listing supersedes stale descendants even if an outer root failed.
        foreach (var old in previous?.Entries ?? [])
        {
            if (entries.ContainsKey(old.Path) || Excluded(old.Path, excluded) ||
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
            issues.OrderBy(i => i.Path, Paths).ToArray(), timestamp) { Journal = Pruned(previous?.Journal, timestamp) };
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
        try { return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Paths.Equals(Full(path), path); }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }

    private static bool Within(string path, string root) => Paths.Equals(path, root) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static bool Excluded(string path, string? output)
    {
        if (output == null) return false;
        if (Paths.Equals(path, output) || Paths.Equals(path, output + ".lock") ||
            Paths.Equals(path, output + "-journal") || Paths.Equals(path, output + "-wal") ||
            Paths.Equals(path, output + "-shm")) return true;
        var prefix = output + ".";
        return path.Length == prefix.Length + 32 + 4 &&
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(path[prefix.Length..^4], "N", out _);
    }

    private sealed class DirectoryRedirectException : IOException;
}

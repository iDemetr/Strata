using System.Text.Json;
using System.Text.Json.Serialization;

namespace CORE.Indexing;

public static partial class PathIndex
{
    private sealed record StoredIndex(string Format, PathIndexDocument Index);
    private const string Format = "Strata.PathIndex";
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = false
    };

    private static bool IsDatabase(string path)
    {
        EnsurePlainParent(path);
        EnsurePlainFile(path);
        using var file = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[16];
        return file.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false) == signature.Length &&
            signature.SequenceEqual("SQLite format 3\0"u8);
    }

    public static PathIndexDocument Load(string path)
    {
        path = Full(path);
        var index = IsDatabase(path) ? ReadDatabase(path, out _) : Decode(File.ReadAllBytes(path));
        return index with { Journal = Pruned(index.Journal, DateTimeOffset.UtcNow) };
    }

    private static PathIndexDocument OpenForUpdate(string path, out string revision)
    {
        if (!IsDatabase(path))
            throw new InvalidDataException("Expected a Strata SQLite index. Import legacy JSON into a new database first.");
        return ReadDatabase(path, out revision);
    }

    public static PathIndexDocument ImportJson(string source, string destination)
    {
        source = Full(source);
        destination = Full(destination);
        if (Paths.Equals(source, destination) || IsDatabase(source))
            throw new ArgumentException("Select a legacy JSON index and a separate new database.");
        var index = Decode(File.ReadAllBytes(source));
        return SaveCore(destination, index, null, true);
    }

    public static IndexEntry[] SearchFile(string path, string query, IndexSearchMode mode, out IndexIssue[] issues)
    {
        path = Full(path);
        if (IsDatabase(path)) return SearchDatabase(path, query, mode, out issues);
        var legacy = Decode(File.ReadAllBytes(path));
        issues = legacy.Issues;
        return Search(legacy, query, mode);
    }

    public static (PathIndexDocument Header, long Count, long Stale) Status(string path)
    {
        path = Full(path);
        if (IsDatabase(path)) return DatabaseStatus(path);
        var legacy = Decode(File.ReadAllBytes(path));
        return (legacy with { Entries = [] }, legacy.Entries.Length, legacy.Entries.Count(e => e.Stale));
    }

    public static IEnumerable<IndexedFileEvidence> FileEvidence(string path, string query, out IndexIssue[] issues)
    {
        path = Full(path);
        var snapshot = IsDatabase(path) ? ReadDatabase(path, out _, evidenceOnly: true) : Decode(File.ReadAllBytes(path));
        issues = snapshot.Issues;
        return IndexedRecognition.Evidence(snapshot, query);
    }

    private static PathIndexDocument Decode(byte[] bytes)
    {
        StoredIndex? stored;
        try { stored = JsonSerializer.Deserialize<StoredIndex>(bytes, Json); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid path index JSON.", ex); }
        if (stored?.Format != Format || stored.Index == null)
            throw new InvalidDataException("Not a Strata path index.");
        Validate(stored.Index);
        return stored.Index;
    }

    private static void Validate(PathIndexDocument index)
    {
        if (index.Version != Version || index.RefreshedUtc == default ||
            index.Roots is not { Length: > 0 } || index.Roots.Any(r => !Canonical(r)) ||
            index.Roots.Distinct(Paths).Count() != index.Roots.Length ||
            index.Entries == null || index.Issues == null ||
            index.Entries.Any(e => e == null || !Canonical(e.Path) || e.LastSeenUtc == default ||
                e.SizeBytes is < 0 || e.IsDirectory && (e.SizeBytes != null || e.Metadata != null) ||
                !IndexMetadata.Valid(e.Path, e.Metadata) ||
                !index.Roots.Any(root => Within(e.Path, root))) ||
            index.Entries.Select(e => e.Path).Distinct(Paths).Count() != index.Entries.Length ||
            index.Issues.Any(i => i == null || !Canonical(i.Path) || string.IsNullOrWhiteSpace(i.Reason) ||
                !index.Roots.Any(root => Within(i.Path, root))))
            throw new InvalidDataException("Invalid path index.");
        ValidateJournal(index);
    }

    /// <summary>Replace only a valid Strata index, or create a new file without overwriting.</summary>
    public static void Save(string path, PathIndexDocument index) => SaveCore(path, index, null, false);

    private static PathIndexDocument SaveCore(string path, PathIndexDocument index, string? expected,
        bool checkExpected, PathIndexDocument? previous = null)
    {
        Validate(index);
        var savedAt = DateTimeOffset.UtcNow;
        if (index.Journal != null && savedAt < index.RefreshedUtc)
            throw new InvalidOperationException("The clock precedes the index. Journal records were not saved.");
        index = index with { Journal = Pruned(index.Journal, savedAt) };
        path = Full(path);
        EnsurePlainParent(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        if (!checkExpected && File.Exists(path))
            previous = OpenForUpdate(path, out expected);
        if (expected != null)
            WriteDatabase(path, index, expected, previous);
        else
        {
            if (File.Exists(path)) throw new IOException("Destination already exists.");
            if (index.Entries.Any(e => Excluded(e.Path, path)))
                throw new InvalidDataException("An index cannot contain its own output files.");
            CheckSidecars(path);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            WriteDatabase(temp, index, null);
            var published = false;
            try
            {
                EnsurePlainParent(path);
                EnsurePlainFile(temp);
                CheckSidecars(path);
                File.Move(temp, path, overwrite: false);
                published = true;
            }
            finally
            {
                if (!published && File.Exists(temp))
                {
                    EnsurePlainParent(temp);
                    EnsurePlainFile(temp);
                    File.Delete(temp);
                }
            }
        }
        return index;
    }

    /// <summary>Explicit filesystem refresh. The output and its temporary files are excluded.</summary>
    public static PathIndexDocument Refresh(string indexPath, IEnumerable<string> roots, bool metadata = false)
        => RefreshCore(indexPath, roots, null, metadata);

    /// <summary>Explicitly index all enumerated volume roots, retaining unavailable previous volumes.</summary>
    public static PathIndexDocument RefreshAllVolumes(string indexPath)
        => RefreshCore(indexPath, null, new SystemVolumeRoots(), false);

    private sealed class SystemVolumeRoots : IVolumeRootSource
    {
        public string[] GetRoots() => DriveInfo.GetDrives().Select(d => d.Name).ToArray();
    }

    private static PathIndexDocument RefreshCore(string indexPath, IEnumerable<string>? roots, IVolumeRootSource? volumes,
        bool metadata)
    {
        indexPath = Full(indexPath);
        EnsurePlainParent(indexPath);
        PathIndexDocument? previous = null;
        string? expected = null;
        if (File.Exists(indexPath))
            previous = OpenForUpdate(indexPath, out expected);
        var source = new FileSystemSource();
        var index = volumes == null
            ? Build(roots!, source, previous, excludedPath: indexPath)
            : BuildAllVolumes(volumes, source, previous, excludedPath: indexPath);
        if (metadata) ObserveMetadata(index);
        return SaveCore(indexPath, index, expected, true, previous);
    }

    /// <summary>Re-read only explicitly supplied files that still match a fresh index observation.</summary>
    public static PathIndexDocument EnrichFiles(string indexPath, IEnumerable<string> files)
    {
        indexPath = Full(indexPath);
        ArgumentNullException.ThrowIfNull(files);
        var selected = files.Distinct(Paths).ToArray();
        if (selected.Length == 0 || selected.Any(p => !Canonical(p) ||
            !(p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Supply absolute canonical EXE or LNK file paths.");
        var previous = OpenForUpdate(indexPath, out var revision);
        var wanted = selected.ToHashSet(Paths);
        var observations = previous.Entries.Where(e => wanted.Contains(e.Path) && !e.IsDirectory && !e.Stale)
            .ToDictionary(e => e.Path, Paths);
        if (observations.Count != selected.Length || selected.Any(p => previous.Issues.Any(i => Within(p, i.Path))))
            throw new InvalidOperationException("An input is absent, stale or incomplete. Refresh its root first.");
        var updated = new Dictionary<string, IndexMetadata>(Paths);
        foreach (var path in selected)
        {
            var result = ObserveFile(path, observations[path]);
            if (result.Issue == "ChangedDuringRead")
                throw new IOException("An input no longer matches the index. Refresh its root first.");
            updated.Add(path, result);
        }
        var entries = previous.Entries.Select(e => updated.TryGetValue(e.Path, out var metadata)
            ? e with { Metadata = metadata } : e).ToArray();
        return SaveCore(indexPath, previous with { Entries = entries }, revision, true, previous);
    }

    // Only fresh results from this explicit traversal are eligible.
    private static void ObserveMetadata(PathIndexDocument index)
    {
        for (var i = 0; i < index.Entries.Length; i++)
        {
            var entry = index.Entries[i];
            if (entry.IsDirectory || entry.Stale || !(entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))) continue;
            index.Entries[i] = entry with { Metadata = ObserveFile(entry.Path, entry) };
        }
    }

    private static IndexMetadata ObserveFile(string path, IndexEntry entry)
    {
        bool Unchanged()
        {
            EnsurePlainParent(path);
            var file = new FileInfo(path);
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                file.LastWriteTimeUtc == entry.LastWriteUtc && file.Length == entry.SizeBytes;
        }
        try
        {
            if (Unchanged() && IndexMetadata.Read(path) is { } observed && Unchanged()) return observed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new(null, null, "ChangedDuringRead");
    }

    private static void EnsurePlainParent(string path)
    {
        var parent = Directory.GetParent(path) ?? throw new IOException("Select an index file.");
        EnsurePlainDirectory(parent.FullName);
    }

    private static void EnsurePlainDirectory(string path)
    {
        var ancestors = new Stack<string>();
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            ancestors.Push(dir.FullName);
        while (ancestors.TryPop(out var dir))
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new DirectoryRedirectException();
    }

    private static void EnsurePlainFile(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Index files cannot be redirects.");
    }

    // Enumerate one directory at a time. Never open file contents or follow redirects.
    private sealed class FileSystemSource : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            EnsurePlainDirectory(path);
            var nodes = new List<IndexNode>();
            foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                var attributes = item.Attributes;
                var redirect = attributes.HasFlag(FileAttributes.ReparsePoint);
                nodes.Add(new(item.FullName, attributes.HasFlag(FileAttributes.Directory),
                    redirect ? null : item.LastWriteTimeUtc, redirect,
                    !redirect && item is FileInfo file ? file.Length : null));
            }
            return nodes;
        }
    }
}

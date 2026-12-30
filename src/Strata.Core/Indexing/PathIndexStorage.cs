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

    public static PathIndexDocument Load(string path)
    {
        path = Full(path);
        EnsurePlainParent(path);
        EnsurePlainFile(path);
        var index = Decode(File.ReadAllBytes(path));
        return index with { Journal = Pruned(index.Journal, DateTimeOffset.UtcNow) };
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
                e.SizeBytes is < 0 || e.IsDirectory && e.SizeBytes != null ||
                !index.Roots.Any(root => Within(e.Path, root))) ||
            index.Entries.Select(e => e.Path).Distinct(Paths).Count() != index.Entries.Length ||
            index.Issues.Any(i => i == null || !Canonical(i.Path) || string.IsNullOrWhiteSpace(i.Reason) ||
                !index.Roots.Any(root => Within(i.Path, root))))
            throw new InvalidDataException("Invalid path index.");
        ValidateJournal(index);
    }

    /// <summary>Replace only a valid Strata index, or create a new file without overwriting.</summary>
    public static void Save(string path, PathIndexDocument index) => SaveCore(path, index, null, false);

    private static void SaveCore(string path, PathIndexDocument index, byte[]? expected, bool checkExpected)
    {
        Validate(index);
        var savedAt = DateTimeOffset.UtcNow;
        if (index.Journal != null && savedAt < index.RefreshedUtc)
            throw new InvalidOperationException("The clock precedes the index. Journal records were not saved.");
        index = index with { Journal = Pruned(index.Journal, savedAt) };
        path = Full(path);
        if (index.Entries.Any(e => Excluded(e.Path, path)))
            throw new InvalidDataException("An index cannot contain its own output files.");
        EnsurePlainParent(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        byte[]? original = null;
        if (File.Exists(path))
        {
            EnsurePlainFile(path);
            original = File.ReadAllBytes(path);
            _ = Decode(original);
        }
        if (checkExpected && (expected == null ? original != null :
                original == null || !expected.AsSpan().SequenceEqual(original)))
            throw new IOException("Index changed during the refresh.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new StoredIndex(Format, index), Json);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var created = false;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(bytes);
                output.Flush(true);
            }
            EnsurePlainParent(path);
            if (original != null)
            {
                EnsurePlainFile(path);
                if (!original.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                    throw new IOException("Index changed during the update.");
            }
            File.Move(temp, path, overwrite: original != null);
            created = false;
        }
        finally { if (created) File.Delete(temp); }
    }

    /// <summary>Explicit filesystem refresh. The output and its temporary files are excluded.</summary>
    public static PathIndexDocument Refresh(string indexPath, IEnumerable<string> roots)
        => RefreshCore(indexPath, roots, null);

    /// <summary>Explicitly index all enumerated volume roots, retaining unavailable previous volumes.</summary>
    public static PathIndexDocument RefreshAllVolumes(string indexPath)
        => RefreshCore(indexPath, null, new SystemVolumeRoots());

    private sealed class SystemVolumeRoots : IVolumeRootSource
    {
        public string[] GetRoots() => DriveInfo.GetDrives().Select(d => d.Name).ToArray();
    }

    private static PathIndexDocument RefreshCore(string indexPath, IEnumerable<string>? roots, IVolumeRootSource? volumes)
    {
        indexPath = Full(indexPath);
        EnsurePlainParent(indexPath);
        PathIndexDocument? previous = null;
        byte[]? expected = null;
        if (File.Exists(indexPath))
        {
            EnsurePlainFile(indexPath);
            expected = File.ReadAllBytes(indexPath);
            previous = Decode(expected);
        }
        var source = new FileSystemSource();
        var index = volumes == null
            ? Build(roots!, source, previous, excludedPath: indexPath)
            : BuildAllVolumes(volumes, source, previous, excludedPath: indexPath);
        SaveCore(indexPath, index, expected, true);
        return index;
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

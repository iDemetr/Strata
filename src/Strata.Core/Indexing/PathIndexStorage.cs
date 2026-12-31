using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using CORE.Library;
using CORE.Plugins.Library;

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

    private static PathIndexDocument OpenForUpdate(string path, out string revision, IndexBuildProgress? progress = null)
    {
        if (!IsDatabase(path))
            throw new InvalidDataException("Expected a Strata SQLite index. Import legacy JSON into a new database first.");
        return ReadDatabase(path, out revision, progress: progress);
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

    private static bool ValidEntry(IndexEntry entry, string[] roots)
    {
        if (entry == null || !Canonical(entry.Path) || entry.LastSeenUtc == default ||
            entry.SizeBytes is < 0 || entry.IsDirectory && (entry.SizeBytes != null || entry.Metadata != null) ||
            !entry.ValidMetadata()) return false;
        foreach (var root in roots)
            if (Within(entry.Path, root)) return true;
        return false;
    }

    private static void Validate(PathIndexDocument index, IndexBuildProgress? progress = null)
    {
        bool WithinRoots(string path)
        {
            foreach (var root in index.Roots)
                if (Within(path, root)) return true;
            return false;
        }

        if (index.Version != Version || index.RefreshedUtc == default ||
            index.Roots == null || index.Roots.Length == 0 && !(index.AllVolumes && index.Topology != null) || index.Roots.Any(r => !Canonical(r)) ||
            index.Roots.Distinct(Paths).Count() != index.Roots.Length ||
            index.Entries == null || index.Issues == null ||
            !ValidEntries(index.Entries, index.Roots, progress) ||
            (!StrictlyOrdered(index.Entries, progress) && !UniquePaths(index.Entries, progress)) ||
            index.Issues.Any(i => i == null || !Canonical(i.Path) || string.IsNullOrWhiteSpace(i.Reason) ||
                !WithinRoots(i.Path)))
            throw new InvalidDataException("Invalid path index.");
        if (index.Topology != null && (!index.AllVolumes || !index.Topology.Valid() ||
            !index.Roots.ToHashSet(Paths).SetEquals(index.Topology.Volumes.Where(v => v.Root != null).Select(v => v.Root!))))
            throw new InvalidDataException("Invalid volume topology.");
        ValidateJournal(index);
        if (index.MonitorCheckpointUtc == default(DateTimeOffset) ||
            index.MonitorGaps is { } monitorGaps && (monitorGaps.Length > 256 ||
            monitorGaps.Any(g => g == null || !Canonical(g.Root) || g.FromUtc == default ||
                g.UntilUtc <= g.FromUtc || index.MonitorCheckpointUtc == null ||
                g.UntilUtc > index.MonitorCheckpointUtc ||
                g.Reason is not ("MonitorStopped" or "SourceUnavailable" or "EventOverflow" or
                    "TopologyUnresolved" or "ReconciledWithoutEvents" or "SourceRebound"))))
            throw new InvalidDataException("Invalid monitor history.");
    }

    private static bool ValidEntries(IndexEntry[] entries, string[] roots, IndexBuildProgress? progress)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            if ((i & 1023) == 0) { progress?.Check(); progress?.Tick(); }
            if (!ValidEntry(entries[i], roots)) return false;
        }
        return true;
    }

    // Saved indexes normally arrive in path order. Reuse that array for sparse
    // probes instead of retaining a second million-entry table while building cards.
    internal sealed class EntryLookup
    {
        private readonly IndexEntry[] entries;
        private readonly Dictionary<string, IndexEntry>? unordered;

        internal EntryLookup(IndexEntry[] entries)
        {
            this.entries = entries;
            if (!StrictlyOrdered(entries))
                unordered = entries.ToDictionary(e => e.Path, Paths);
        }

        internal IndexEntry this[string path] =>
            TryGetValue(path, out var entry) ? entry : throw new KeyNotFoundException();

        internal bool TryGetValue(string path,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IndexEntry? entry)
        {
            if (unordered != null) return unordered.TryGetValue(path, out entry);
            int low = 0, high = entries.Length - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2;
                var comparison = Paths.Compare(entries[middle].Path, path);
                if (comparison < 0) low = middle + 1;
                else if (comparison > 0) high = middle - 1;
                else
                {
                    entry = entries[middle];
                    return true;
                }
            }
            entry = null;
            return false;
        }
    }

    private static bool StrictlyOrdered(IndexEntry[] entries, IndexBuildProgress? progress = null)
    {
        for (var i = 1; i < entries.Length; i++)
        {
            if ((i & 1023) == 0) { progress?.Check(); progress?.Tick(); }
            if (Paths.Compare(entries[i - 1].Path, entries[i].Path) >= 0) return false;
        }
        return true;
    }

    private static bool UniquePaths(IndexEntry[] entries, IndexBuildProgress? progress)
    {
        var paths = new HashSet<string>(Paths);
        for (var i = 0; i < entries.Length; i++)
        {
            if ((i & 1023) == 0) { progress?.Check(); progress?.Tick(); }
            if (!paths.Add(entries[i].Path)) return false;
        }
        return true;
    }

    /// <summary>Replace only a valid Strata index, or create a new file without overwriting.</summary>
    public static void Save(string path, PathIndexDocument index) => SaveCore(path, index, null, false);

    private static PathIndexDocument SaveCore(string path, PathIndexDocument index, string? expected,
        bool checkExpected, PathIndexDocument? previous = null, IndexBuildProgress? progress = null,
        string? revision = null, byte[]? inventory = null)
    {
        progress?.Check();
        Validate(index, progress);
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
            WriteDatabase(path, index, expected, previous, progress, revision, inventory);
        else
        {
            if (File.Exists(path)) throw new IOException("Destination already exists.");
            if (index.Entries.Any(e => Excluded(e.Path, path)))
                throw new InvalidDataException("An index cannot contain its own output files.");
            CheckSidecars(path);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            WriteDatabase(temp, index, null, progress: progress, revision: revision, inventory: inventory);
            var published = false;
            try
            {
                progress?.Check();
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

    public static PathIndexDocument Refresh(string indexPath, IEnumerable<string> roots, bool metadata,
        Action<PathIndexProgress>? report, CancellationToken cancellationToken)
        => RefreshCore(indexPath, roots, null, metadata, progress: new(report, cancellationToken));

    /// <summary>Explicitly index all enumerated volume roots, retaining unavailable previous volumes.</summary>
    public static PathIndexDocument RefreshAllVolumes(string indexPath)
        => RefreshCore(indexPath, null, new WindowsVolumeTopologySource(), false);

    public static PathIndexDocument RefreshAllVolumes(string indexPath, Action<PathIndexProgress>? report,
        CancellationToken cancellationToken)
        => RefreshCore(indexPath, null, new WindowsVolumeTopologySource(), false, progress: new(report, cancellationToken));
    internal static PathIndexDocument RefreshInventory(string indexPath, IEnumerable<string>? roots,
        Func<PathIndexDocument, Func<string, bool>, string, byte[]?> collect, Action<PathIndexProgress>? report = null,
        CancellationToken cancellationToken = default)
        => RefreshCore(indexPath, roots, roots == null ? new WindowsVolumeTopologySource() : null, true, collect,
            new(report, cancellationToken));
    private static PathIndexDocument RefreshCore(string indexPath, IEnumerable<string>? roots, IVolumeTopologySource? volumes,
        bool metadata, Func<PathIndexDocument, Func<string, bool>, string, byte[]?>? collect = null, IndexBuildProgress? progress = null)
    {
        progress ??= new(null, default);
        progress.Check();
        indexPath = Full(indexPath);
        EnsurePlainParent(indexPath);
        PathIndexDocument? previous = null;
        string? expected = null;
        if (File.Exists(indexPath))
        {
            progress.Phase("loading");
            progress.Check();
            previous = OpenForUpdate(indexPath, out expected, progress);
        }
        progress.Check();
        var source = new FileSystemSource();
        var index = volumes == null
            ? BuildCore(roots!, source, previous, null, indexPath, null, progress)
            : BuildWindowsVolumes(volumes, source, previous, indexPath, progress);
        bool Verified(string path)
        {
            if (volumes == null) return true;
            var volume = index.Topology?.Volumes.Where(v => v.Available && v.Root != null &&
                Within(path, v.Root)).OrderByDescending(v => v.Root!.Length).FirstOrDefault();
            return volume?.Root != null && WindowsVolumeTopologySource.Matches(volume.Root, volume.Identity);
        }
        if (metadata)
        {
            progress.Phase("metadata");
            ObserveMetadata(index, Verified, progress);
        }
        progress.Check();
        var revision = collect == null ? null : Guid.NewGuid().ToString("N");
        var inventory = collect?.Invoke(index, Verified, revision!);
        progress.Check();
        progress.Phase("saving");
        var saved = SaveCore(indexPath, index, expected, true, previous, progress, revision, inventory);
        progress.SavedEntries = saved.Entries.Length;
        progress.Phase("finished");
        return saved;
    }

    private static PathIndexDocument BuildWindowsVolumes(IVolumeTopologySource volumes, IPathIndexSource source,
        PathIndexDocument? previous, string excludedPath, IndexBuildProgress progress)
    {
        var now = DateTimeOffset.UtcNow;
        progress.Check();
        var observation = volumes.Enumerate(now);
        progress.Check();
        var snapshot = new FixedTopologySource(observation);
        return BuildAllVolumesCore(snapshot, new VerifiedVolumeSource(observation, source,
            WindowsVolumeTopologySource.Matches), previous, now, excludedPath, progress);
    }

    private sealed class FixedTopologySource(VolumeEnumeration observation) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => observation;
    }

    internal sealed class VerifiedVolumeSource(VolumeEnumeration observation, IPathIndexSource source,
        Func<string, string, bool> matches) : IPathIndexSource
    {
        private readonly (VolumeObservation Volume, string Mount)[] mounts = observation.Volumes
            .SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
            .OrderByDescending(x => x.Mount.Length).ToArray();

        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            var volume = mounts.FirstOrDefault(x => Within(path, x.Mount));
            if (volume.Volume is not { Available: true } || !matches(volume.Mount, volume.Volume.Identity))
                throw new DriveNotFoundException();
            IReadOnlyList<IndexNode> children;
            // Read local volumes by their GUID. Ordinary redirects remain forbidden.
            if (volume.Volume.Identity.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                // Within above verified the mount boundary. Avoid GetRelativePath,
                // which normalizes both paths and can expand Windows short names.
                var offset = volume.Mount.Length;
                if (offset < path.Length && path[offset] == Path.DirectorySeparatorChar) offset++;
                if (offset < path.Length)
                {
                    var componentStart = offset;
                    for (var i = offset; i <= path.Length; i++)
                    {
                        if (i < path.Length && path[i] != Path.DirectorySeparatorChar)
                        {
                            if (path[i] is ':' or '/') throw new IOException("Invalid volume-relative path.");
                            continue;
                        }
                        var component = path.AsSpan(componentStart, i - componentStart);
                        if (component.Length == 0 || component.SequenceEqual(".") || component.SequenceEqual(".."))
                            throw new IOException("Invalid volume-relative path.");
                        componentStart = i + 1;
                    }
                }
                var physical = offset == path.Length ? volume.Volume.Identity :
                    Path.Combine(volume.Volume.Identity, path[offset..]);
                children = source.ReadDirectory(physical).Select(n => n with
                {
                    Path = Path.Combine(path, Path.GetFileName(n.Path))
                }).ToArray();
            }
            else children = source.ReadDirectory(path);
            // The mapping can change during enumeration, including a network reconnect.
            if (!matches(volume.Mount, volume.Volume.Identity)) throw new DriveNotFoundException();
            return children;
        }
    }
    /// <summary>Re-read only explicitly supplied files that still match a fresh index observation.</summary>
    public static PathIndexDocument EnrichFiles(string indexPath, IEnumerable<string> files) =>
        EnrichFiles(indexPath, files, WindowsVolumeTopologySource.Matches);

    internal static PathIndexDocument EnrichFiles(string indexPath, IEnumerable<string> files,
        Func<string, string, bool> matches)
    {
        indexPath = Full(indexPath);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(matches);
        var selected = files.Distinct(Paths).ToArray();
        if (selected.Length == 0 || selected.Any(p => !Canonical(p) ||
            !(p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Supply absolute canonical EXE or LNK file paths.");
        var previous = OpenForUpdate(indexPath, out var revision);
        var wanted = selected.ToHashSet(Paths);
        var observations = previous.Entries.Where(e => wanted.Contains(e.Path) && !e.IsDirectory && !e.Stale)
            .ToDictionary(e => e.Path, Paths);
        var blocked = previous.Issues.Select(i => i.Path)
            .Concat(previous.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        if (observations.Count != selected.Length ||
            observations.Values.Any(e => !MetadataEligible(previous, e, blocked)))
            throw new InvalidOperationException("An input is absent, stale or incomplete. Refresh its root first.");
        var updated = new Dictionary<string, IndexMetadata>(Paths);
        foreach (var path in selected)
        {
            var result = ReadIndexedMetadata(previous, observations[path], matches);
            if (result.Issue == "ChangedDuringRead")
                throw new IOException("An input no longer matches the index. Refresh its root first.");
            updated.Add(path, result);
        }
        var entries = previous.Entries.Select(e => updated.TryGetValue(e.Path, out var metadata)
            ? e with { Metadata = metadata } : e).ToArray();
        return SaveCore(indexPath, previous with { Entries = entries }, revision, true, previous);
    }

    // Only fresh results from this explicit traversal are eligible.
    private static void ObserveMetadata(PathIndexDocument index, Func<string, bool> verified, IndexBuildProgress progress)
    {
        var blocked = index.Issues.Select(i => i.Path)
            .Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (blocked.Contains(p)) return true;
            return false;
        }
        for (var i = 0; i < index.Entries.Length; i++)
        {
            progress.Check();
            if ((i & 1023) == 0) progress.Tick();
            var entry = index.Entries[i];
            if (entry.IsDirectory || entry.Stale || !(entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) || Blocked(entry.Path)) continue;
            index.Entries[i] = entry with { Metadata = verified(entry.Path) ?
                ObserveFile(entry.Path, entry, verified) : new(null, null, "ChangedDuringRead") };
        }
    }

    private static IndexMetadata ObserveFile(string path, IndexEntry entry, Func<string, bool> verified)
    {
        bool Unchanged()
        {
            if (!verified(path)) return false;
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

    private static bool MetadataEligible(PathIndexDocument index, IndexEntry entry, HashSet<string> blocked)
    {
        if (entry.IsDirectory || entry.Stale || entry.SizeBytes == null ||
            !(entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
              entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))) return false;
        for (string? p = entry.Path; p != null; p = Path.GetDirectoryName(p))
            if (blocked.Contains(p)) return false;
        return !index.AllVolumes || MetadataVolume(index, entry.Path) != null;
    }

    private static (IndexedVolume Volume, string Mount)? MetadataVolume(PathIndexDocument index, string path)
    {
        (IndexedVolume Volume, string Mount)? best = null;
        bool ambiguous = false;
        foreach (var volume in index.Topology?.Volumes ?? [])
            foreach (var mount in volume.Mounts)
            {
                if (!Within(path, mount)) continue;
                if (best == null || mount.Length > best.Value.Mount.Length)
                {
                    best = (volume, mount);
                    ambiguous = false;
                }
                else if (mount.Length == best.Value.Mount.Length) ambiguous = true;
            }
        return !ambiguous && best.HasValue && best.Value.Volume.Available ? best : null;
    }

    internal static IndexMetadata MonitorReadMetadata(PathIndexDocument index, IndexEntry entry) =>
        ReadIndexedMetadata(index, entry, WindowsVolumeTopologySource.Matches);

    // Callers exclude blocked ancestors before reading any file in the batch.
    private static IndexMetadata ReadIndexedMetadata(PathIndexDocument index, IndexEntry entry,
        Func<string, string, bool> matches)
    {
        if (entry.IsDirectory || entry.Stale || entry.SizeBytes == null || !Canonical(entry.Path) ||
            !(entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
              entry.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Metadata requires a fresh, complete file observation.");
        var volume = MetadataVolume(index, entry.Path);
        bool Verified(string path) => !index.AllVolumes || volume.HasValue &&
            matches(volume.Value.Mount, volume.Value.Volume.Identity);
        return ObserveFile(entry.Path, entry, Verified);
    }

    internal static string ReadFreshManifest(IndexEntry entry, Func<string, bool> verified, int limit)
    {
        bool Unchanged()
        {
            if (!verified(entry.Path)) return false;
            EnsurePlainParent(entry.Path);
            var file = new FileInfo(entry.Path);
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                file.Length == entry.SizeBytes && file.LastWriteTimeUtc == entry.LastWriteUtc;
        }
        if (entry.IsDirectory || entry.Stale || entry.SizeBytes is null || entry.SizeBytes > limit || !Unchanged())
            throw new IOException("Manifest is unavailable or changed.");
        using var stream = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != entry.SizeBytes) throw new IOException("Manifest changed.");
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[limit + 1];
        int count = 0, read;
        while (count < buffer.Length && (read = reader.Read(buffer, count, buffer.Length - count)) > 0) count += read;
        if (count > limit || !Unchanged()) throw new IOException("Manifest changed or exceeds limit.");
        return new string(buffer, 0, count);
    }

    // Called only during the fresh traversal. Never accept proofs from a saved observation.
    internal static IndexedIdentityProof[] VerifyCatalog(PathIndexDocument index, ProductCatalog catalog,
        Func<string, bool> verified, CancellationToken cancellationToken = default,
        Func<string, string, bool>? matches = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProductCards.Validate(catalog.Products, catalog.Entries);
        var blocked = index.Issues.Select(i => i.Path)
            .Concat(index.Entries.Where(e => e.IsDirectory && e.Stale).Select(e => e.Path)).ToHashSet(Paths);
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (blocked.Contains(p)) return true;
            return false;
        }
        var targets = CatalogTargets(index, catalog, new SavedScopeResolver(index), Blocked)
            .ToDictionary(t => t.Executable, Paths);
        var proofs = new List<IndexedIdentityProof>();
        foreach (var e in index.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (e.IsDirectory || e.Stale || e.LastSeenUtc != index.RefreshedUtc || e.SizeBytes == null ||
                !e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !targets.TryGetValue(e.Path, out var expected) ||
                Blocked(e.Path)) continue;
            bool Unchanged()
            {
                if (!verified(e.Path) || expected.AliasMount != null &&
                    matches?.Invoke(expected.AliasMount, expected.VolumeIdentity!) != true) return false;
                EnsurePlainParent(e.Path);
                var file = new FileInfo(e.Path);
                return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    file.Length == e.SizeBytes && file.LastWriteTimeUtc == e.LastWriteUtc;
            }
            try
            {
                if (!Unchanged()) continue;
                using var stream = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length != e.SizeBytes) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                cancellationToken.ThrowIfCancellationRequested();
                if (Unchanged() && Paths.Equals(hash, expected.Entry.Sha256))
                    proofs.Add(new(e.Path, hash, index.RefreshedUtc)
                    {
                        RecordedExecutablePath = expected.AliasMount == null ? null : expected.Recorded
                    });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return proofs.ToArray();
    }

    public static string ValidateObservationDestination(string database, string output)
    {
        database = Full(database);
        output = Full(output);
        EnsurePlainParent(database);
        EnsurePlainParent(output);
        if (Excluded(output, database) || Paths.Equals(output, database))
            throw new ArgumentException("Observation output must be separate from the index and its sidecars.");
        if (File.Exists(output) || Directory.Exists(output)) throw new IOException("Observation output already exists.");
        return output;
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

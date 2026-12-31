using CORE.Modules;
using CORE.Entities;
using System.IO.Compression;
using System.Security.Cryptography;

namespace CORE.Backup;

public static class BackupArchive
{
    private static readonly IBackupModule Format = ModuleRegistry.BuiltInZip;
    private const int MaxEntries = 100_000;
    private const long MaxBytes = 1L << 40;

    private sealed record SourceFile(string RootId, string Relative, string FullPath, bool Directory,
        long Length, DateTime Modified);
    private sealed record SourceTree(BackupRoot Root, string Path, List<SourceFile> Files);

    public static BackupManifest Create(string archive, IEnumerable<string> sources,
        CancellationToken cancellationToken = default) =>
        CreateCore(archive, sources, null, cancellationToken);

    public static BackupManifest Create(string archive, ResourceSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.Items.IsDefaultOrEmpty || selection.Unsupported.IsDefault ||
            !selection.Unsupported.IsEmpty || selection.Gaps.IsDefault || !selection.Gaps.IsEmpty)
            throw new ArgumentException("Selection is empty, unsupported, or has observation gaps.", nameof(selection));

        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in selection.Items)
        {
            if (item?.Resource is not { Supported: true } resource ||
                resource.State is not (ObservationState.Fresh or ObservationState.Unobserved) ||
                string.IsNullOrWhiteSpace(resource.Location) || !Path.IsPathFullyQualified(resource.Location))
                throw new ArgumentException("Selection contains an unsupported or stale resource.", nameof(selection));
            string canonical;
            try { canonical = Full(resource.Location); }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            { throw new ArgumentException("Selection contains an unsupported path.", nameof(selection), ex); }
            if (!string.Equals(canonical, resource.Location, StringComparison.Ordinal))
                throw new ArgumentException("Selection paths must be canonical.", nameof(selection));
            if (expected.TryGetValue(canonical, out var kind) && kind != resource.Kind)
                throw new ArgumentException("Selection contains conflicting resource kinds.", nameof(selection));
            expected[canonical] = resource.Kind;
        }
        // History gaps and unknown sizes describe observations, not the current file contents.
        return CreateCore(archive, expected.Keys, expected, cancellationToken);
    }

    private static BackupManifest CreateCore(string archive, IEnumerable<string> sources,
        IReadOnlyDictionary<string, string>? expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var selections = sources.Select(Full).Distinct(StringComparer.Ordinal).ToArray();
        var spellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var selection in selections)
        {
            for (string? part = selection; part != null; part = Path.GetDirectoryName(part))
            {
                if (spellings.TryGetValue(part, out var previous) && previous != part)
                    throw new IOException($"Ambiguous path casing: {part}");
                spellings[part] = part;
            }
        }
        if (selections.Length == 0) throw new ArgumentException("Select at least one source.", nameof(sources));
        cancellationToken.ThrowIfCancellationRequested();
        var target = Full(archive);
        CheckAncestors(target);
        if (File.Exists(target) || Directory.Exists(target))
            throw new IOException($"Archive already exists: {target}");
        foreach (var selection in selections) CheckAncestors(selection, requireLeaf: true);
        var roots = selections.Where(p => !selections.Any(q =>
            !Same(p, q) && Directory.Exists(q) && Within(p, q))).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var root in roots)
            if (Same(target, root) || (Directory.Exists(root) && Within(target, root)))
                throw new IOException("Archive must be outside selected sources.");
        var trees = Scan(roots, cancellationToken, expected);
        CheckSelections(selections, trees);
        var entries = new List<BackupEntry>();
        foreach (var file in trees.SelectMany(t => t.Files))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? hash = null;
            if (!file.Directory)
            {
                using var input = OpenSource(file);
                hash = Hash(input, cancellationToken);
                CheckState(file);
            }
            entries.Add(new(file.RootId, file.Relative, file.Directory, file.Length, hash));
        }
        var manifest = new BackupManifest(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
            trees.Select(t => t.Root).ToArray(), entries);
        ValidateManifest(manifest);
        var parent = Path.GetDirectoryName(target) ?? throw new IOException("Archive needs a parent directory.");
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
        var temporary = Path.Combine(parent, ".strata-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            CheckAncestors(temporary);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                created = true;
                var byName = trees.SelectMany(t => t.Files).ToDictionary(f => (f.RootId, f.Relative));
                Format.Write(output, manifest, entry => OpenSource(byName[(entry.RootId, entry.Path)]), cancellationToken);
                output.Flush();
                output.Position = 0;
                Read(output, verify: true, cancellationToken);
            }
            var after = Scan(roots, cancellationToken, expected);
            CheckSelections(selections, after);
            if (!trees.SelectMany(t => t.Files).SequenceEqual(after.SelectMany(t => t.Files)))
                throw new IOException("Source selection changed during backup.");
            cancellationToken.ThrowIfCancellationRequested();
            CheckAncestors(target);
            File.Move(temporary, target, overwrite: false);
            created = false;
            return manifest;
        }
        finally
        {
            // Only remove the temporary file created by this operation.
            if (created) { CheckAncestors(temporary); File.Delete(temporary); }
        }
    }

    public static BackupManifest Inspect(string archive)
    {
        using var input = OpenArchive(archive);
        return Read(input, verify: false, default);
    }

    public static BackupManifest Verify(string archive)
    {
        using var input = OpenArchive(archive);
        return Read(input, verify: true, default);
    }

    public static IReadOnlyList<RestoreItem> Preview(string archive, string destination)
    {
        using var input = OpenArchive(archive);
        var manifest = Read(input, verify: true, default);
        return Plan(manifest, Full(destination));
    }

    public static IReadOnlyList<RestoreItem> Restore(string archive, string destination, bool skipExisting = false)
    {
        using var input = OpenArchive(archive);
        var manifest = Read(input, verify: true, default);
        var dest = Full(destination);
        var plan = Plan(manifest, dest);
        if (!skipExisting && plan.Any(p => p.Exists))
            throw new IOException("Destination contains existing files. Choose another destination or explicitly skip existing files.");
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var zipped = zip.Entries.ToDictionary(e => e.FullName, StringComparer.Ordinal);
        var plannedFiles = plan.ToDictionary(p => p.Path, StringComparer.OrdinalIgnoreCase);
        // Recheck each path immediately before creating anything. CreateNew never replaces a file.
        foreach (var root in manifest.Roots)
        {
            var rootPath = Path.Combine(dest, root.Id);
            EnsureDirectory(rootPath);
        }
        foreach (var entry in manifest.Entries.OrderBy(e => e.Path.Count(c => c == '/')).ThenByDescending(e => e.IsDirectory))
        {
            var path = Destination(dest, entry.RootId, entry.Path);
            CheckAncestors(path);
            if (entry.IsDirectory) { EnsureDirectory(path); continue; }
            var planned = plannedFiles[path];
            if (planned.Exists && skipExisting) continue;
            EnsureDirectory(Path.GetDirectoryName(path)!);
            CheckAncestors(path);
            using var source = zipped[ZipBackupModule.EntryName(entry)].Open();
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyVerified(source, output, entry, default);
        }
        return plan;
    }

    private static List<RestoreItem> Plan(BackupManifest manifest, string destination)
    {
        CheckAncestors(destination);
        if (File.Exists(destination)) throw new IOException($"Destination is a file: {destination}");
        var result = new List<RestoreItem>();
        foreach (var root in manifest.Roots)
        {
            var path = Path.Combine(destination, root.Id);
            CheckAncestors(path);
            if (File.Exists(path)) throw new IOException($"Directory conflicts with file: {path}");
        }
        foreach (var entry in manifest.Entries)
        {
            var path = Destination(destination, entry.RootId, entry.Path);
            CheckAncestors(path);
            if (entry.IsDirectory)
            {
                if (File.Exists(path)) throw new IOException($"Directory conflicts with file: {path}");
            }
            else
            {
                if (Directory.Exists(path)) throw new IOException($"File conflicts with directory: {path}");
                result.Add(new(path, File.Exists(path)));
            }
        }
        return result;
    }

    private static BackupManifest Read(Stream input, bool verify, CancellationToken token)
    {
        input.Position = 0;
        var manifest = Format.ReadManifest(input);
        ValidateManifest(manifest);
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count != manifest.Entries.Count + 1)
            throw new InvalidDataException("Archive inventory does not match manifest.");
        var items = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in zip.Entries)
        {
            var unixType = (item.ExternalAttributes >> 16) & 0xF000;
            if (unixType == 0xA000 || (item.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                !items.TryAdd(item.FullName, item))
                throw new InvalidDataException("Link or duplicate ZIP entry.");
        }
        foreach (var entry in manifest.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!items.TryGetValue(ZipBackupModule.EntryName(entry), out var item) ||
                item.FullName != ZipBackupModule.EntryName(entry) || item.Length != entry.Size)
                throw new InvalidDataException($"Missing or invalid ZIP entry: {entry.Path}");
            if (verify && !entry.IsDirectory)
            {
                using var stream = item.Open();
                CopyVerified(stream, Stream.Null, entry, token);
            }
        }
        return manifest;
    }

    private static void ValidateManifest(BackupManifest manifest)
    {
        if (manifest.Version != 1 || manifest.SnapshotId == Guid.Empty || manifest.Roots == null ||
            manifest.Entries == null || manifest.Roots.Count == 0 || manifest.Roots.Count > MaxEntries ||
            manifest.Entries.Count > MaxEntries)
            throw new InvalidDataException("Unsupported or invalid backup manifest.");
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exactRoots = new Dictionary<string, BackupRoot>(StringComparer.Ordinal);
        foreach (var root in manifest.Roots)
        {
            if (root == null || !SafeSegment(root.Id) || !roots.Add(root.Id) ||
                string.IsNullOrWhiteSpace(root.SourceKind) || string.IsNullOrWhiteSpace(root.SourcePath))
                throw new InvalidDataException("Invalid backup root.");
            exactRoots.Add(root.Id, root);
        }
        var paths = new Dictionary<string, bool>(StringComparer.Ordinal);
        var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in manifest.Entries)
        {
            if (entry == null || entry.RootId == null || !exactRoots.ContainsKey(entry.RootId) || !SafeRelative(entry.Path) ||
                entry.Size < 0 || entry.Size > MaxBytes - total ||
                (entry.IsDirectory ? entry.Size != 0 || entry.Sha256 != null :
                    entry.Sha256 == null || entry.Sha256.Length != 64 || !entry.Sha256.All(Uri.IsHexDigit)) ||
                !uniquePaths.Add(entry.RootId + "/" + entry.Path) ||
                !paths.TryAdd(entry.RootId + "/" + entry.Path, entry.IsDirectory))
                throw new InvalidDataException("Invalid or duplicate backup entry.");
            total += entry.Size;
        }
        var membersByRoot = manifest.Entries.ToLookup(e => e.RootId, StringComparer.Ordinal);
        foreach (var root in manifest.Roots.Where(r => !r.IsDirectory))
        {
            var members = membersByRoot[root.Id].ToArray();
            if (members.Length != 1 || members[0].IsDirectory || members[0].Path.Contains('/'))
                throw new InvalidDataException("Invalid file root inventory.");
        }
        foreach (var path in paths.Keys)
        {
            var index = path.LastIndexOf('/');
            while (index > path.IndexOf('/'))
            {
                var parent = path[..index];
                if (!paths.TryGetValue(parent, out var directory) || !directory)
                    throw new InvalidDataException("Missing or conflicting parent directory.");
                index = parent.LastIndexOf('/');
            }
        }
    }

    private static void CheckSelections(string[] selections, List<SourceTree> trees)
    {
        var captured = new HashSet<string>(trees.Select(t => t.Path), StringComparer.Ordinal);
        captured.UnionWith(trees.SelectMany(t => t.Files).Select(f => f.FullPath));
        foreach (var selection in selections)
            if (!captured.Contains(selection)) throw new IOException($"Selected source unavailable: {selection}");
    }

    private static List<SourceTree> Scan(string[] paths, CancellationToken token,
        IReadOnlyDictionary<string, string>? expected)
    {
        var trees = new List<SourceTree>();
        int count = 0;
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            CheckAncestors(path, requireLeaf: true);
            var attr = File.GetAttributes(path);
            var directory = (attr & FileAttributes.Directory) != 0;
            CheckKind(path, directory, expected);
            var id = "r" + (i + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            var (kind, sourcePath) = Describe(path);
            var root = new BackupRoot(id, kind, sourcePath, directory);
            var files = new List<SourceFile>();
            if (directory) Walk(path);
            else Add(path, Path.GetFileName(path), false);
            trees.Add(new(root, path, files));
            void Walk(string dir)
            {
                token.ThrowIfCancellationRequested();
                CheckAncestors(dir, requireLeaf: true);
                foreach (var child in Directory.EnumerateFileSystemEntries(dir).Order(StringComparer.OrdinalIgnoreCase))
                {
                    CheckAncestors(child, requireLeaf: true);
                    var isDir = (File.GetAttributes(child) & FileAttributes.Directory) != 0;
                    var relative = Path.GetRelativePath(path, child).Replace('\\', '/');
                    Add(child, relative, isDir);
                    if (isDir) Walk(child);
                }
            }
            void Add(string full, string relative, bool isDir)
            {
                token.ThrowIfCancellationRequested();
                CheckKind(full, isDir, expected);
                if (++count > MaxEntries) throw new IOException("Backup entry limit exceeded.");
                if (!SafeRelative(relative)) throw new IOException($"Unsupported source name: {full}");
                var info = new FileInfo(full);
                files.Add(new(id, relative, full, isDir, isDir ? 0 : info.Length,
                    isDir ? DateTime.MinValue : info.LastWriteTimeUtc));
            }
        }
        return trees;
    }

    private static void CheckKind(string path, bool directory, IReadOnlyDictionary<string, string>? expected)
    {
        if (expected != null && expected.TryGetValue(path, out var kind) &&
            directory != (kind == "Directory"))
            throw new IOException($"Selected resource changed kind: {path}");
    }

    private static FileStream OpenSource(SourceFile file)
    {
        CheckState(file);
        return new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static void CheckState(SourceFile file)
    {
        CheckAncestors(file.FullPath, requireLeaf: true);
        var info = new FileInfo(file.FullPath);
        if (!info.Exists || info.Length != file.Length || info.LastWriteTimeUtc != file.Modified)
            throw new IOException($"Source changed: {file.FullPath}");
    }

    internal static void CopyVerified(Stream input, Stream output, BackupEntry entry, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long length = 0;
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (count > entry.Size - length) throw new InvalidDataException($"Size mismatch: {entry.Path}");
            length += count;
            hash.AppendData(buffer, 0, count);
            output.Write(buffer, 0, count);
        }
        if (length != entry.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), entry.Sha256,
            StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Checksum mismatch: {entry.Path}");
    }

    private static string Hash(Stream stream, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int count;
        while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static (string Kind, string Path) Describe(string path)
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.UserProfile })
        {
            var dir = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try { dir = Full(dir); }
            catch (IOException) { continue; } // A redirected system folder may be outside supported local paths.
            if (Same(path, dir) || Within(path, dir)) return ("system:" + folder, Path.GetRelativePath(dir, path).Replace('\\', '/'));
        }
        return ("absolute", path);
    }

    private static FileStream OpenArchive(string archive)
    {
        var path = Full(archive);
        CheckAncestors(path, requireLeaf: true);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static string Destination(string destination, string root, string relative)
    {
        var path = Full(Path.Combine(destination, root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!Within(path, destination)) throw new InvalidDataException("Destination escapes selected directory.");
        return path;
    }

    private static void EnsureDirectory(string path)
    {
        CheckAncestors(path);
        Directory.CreateDirectory(path);
        CheckAncestors(path, requireLeaf: true);
    }

    private static string Full(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (OperatingSystem.IsWindows())
        {
            var root = Path.GetPathRoot(full);
            if (root == null || root.Length != 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':')
                throw new IOException("Only local drive paths are supported.");
            var remainder = full[root.Length..];
            if (remainder.Length != 0 && !remainder.Split('\\').All(SafeSegment))
                throw new IOException("Unsupported Windows path.");
        }
        return full;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Within(string path, string directory) =>
        !Same(path, directory) && path.StartsWith(Path.EndsInDirectorySeparator(directory) ? directory :
            directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void CheckAncestors(string path, bool requireLeaf = false) =>
        CheckAncestors(path, requireLeaf, File.GetAttributes);

    internal static void CheckAncestors(string path, bool requireLeaf, Func<string, FileAttributes> getAttributes)
    {
        var full = Full(path);
        var parts = new Stack<string>();
        var current = full;
        while (true)
        {
            parts.Push(current);
            var parent = Path.GetDirectoryName(current);
            if (parent == null || Same(current, parent)) break;
            current = parent;
        }
        while (parts.Count != 0)
        {
            current = parts.Pop();
            FileAttributes attributes;
            try { attributes = getAttributes(current); }
            catch (FileNotFoundException) when (!requireLeaf) { return; }
            catch (DirectoryNotFoundException) when (!requireLeaf) { return; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Links and redirects are unsupported: {current}");
            if (parts.Count != 0 && (attributes & FileAttributes.Directory) == 0)
                throw new IOException($"Parent is not a directory: {current}");
        }
    }

    private static bool SafeRelative(string? path) =>
        !string.IsNullOrEmpty(path) && path.Split('/').All(SafeSegment);

    private static bool SafeSegment(string? segment)
    {
        if (string.IsNullOrEmpty(segment) || segment is "." or ".." || segment.EndsWith(' ') ||
            segment.EndsWith('.') || segment.Any(c => c < 32 || c == '"' || "<>:\\|?*/".Contains(c))) return false;
        var stem = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]));
    }
}

using System.Text.Json;
using System.Security.Cryptography;
using CORE.Helpers;
using CORE.Logic.Detectors;

namespace CORE.Library;

public sealed record PublisherAssociation(string ProductPath, string Publisher);
public sealed record FolderLinkOwner(string ProductPath, string Name, string Evidence);
public sealed record FolderLinksReport(string Path, string Role, string Ownership,
    FolderHint[] PurposeEvidence, FolderLinkOwner[] Owners, DiscoveryComponent[] Components);
public sealed record LinkedDataFolder(string Path, string Role, FolderHint[] Evidence, string Ownership);
public sealed record FolderDataReport(string ProductPath, DiscoveryComponent[] Components,
    LinkedDataFolder[] Folders, bool TraversalLimited);

/// <summary>Read-only navigation over explicitly selected roots. Corrections never authorize actions.</summary>
public static class FolderLinks
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private const int MaxDepth = 5;
    private const int MaxDirectories = 10000;
    private sealed record Correction(string Folder, string ProductPath, string Executable, long Length,
        long LastWriteUtcTicks, string? Sha256 = null);
    private sealed record Corrections(int Version, Correction[] Entries);

    public static FolderLinksReport Inspect(string folder, DiscoveryResult discovery,
        IEnumerable<string> dataRoots, string? correctionsPath = null,
        IEnumerable<PublisherAssociation>? publishers = null)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        var path = Full(folder);
        EnsurePlainDirectory(path);
        ArgumentNullException.ThrowIfNull(dataRoots);
        var corrections = ReadCorrections(correctionsPath);
        var report = FolderInspector.Inspect(path);
        var (ownership, owners) = Owners(path, discovery, corrections, publishers);
        var components = discovery.Entries.Where(e => owners.Any(o => Paths.Equals(o.ProductPath, e.Path)))
            .SelectMany(e => e.Components).ToArray();
        var roles = report.Candidates.Select(c => c.Detector).Distinct(Paths).ToArray();
        return new(path, roles.Length switch { 0 => "Unknown", 1 => roles[0], _ => "Ambiguous" },
            ownership, report.Candidates, owners, components);
    }

    public static FolderDataReport FindData(string productPath, DiscoveryResult discovery,
        IEnumerable<string> dataRoots, string? correctionsPath = null,
        IEnumerable<PublisherAssociation>? publishers = null)
    {
        var path = Full(productPath);
        var product = discovery.Entries.SingleOrDefault(e => Paths.Equals(e.Path, path) && Eligible(e))
            ?? throw new ArgumentException("Product is not in the discovered library.", nameof(productPath));
        var corrections = ReadCorrections(correctionsPath);
        var roots = new[] { path }.Concat(dataRoots.Select(Full)).Distinct(Paths).ToArray();
        var visited = new HashSet<string>(Paths);
        var queue = new Queue<(string Path, int Depth)>();
        foreach (var root in roots)
        {
            EnsurePlainDirectory(root);
            queue.Enqueue((root, 0));
        }
        var found = new List<LinkedDataFolder>();
        bool limited = false;
        while (queue.TryDequeue(out var next))
        {
            if (!visited.Add(next.Path)) continue;
            if (visited.Count > MaxDirectories) { limited = true; break; }
            var report = FolderInspector.Inspect(next.Path);
            var (ownership, owners) = Owners(next.Path, discovery, corrections, publishers);
            if (report.Candidates.Length != 0 && owners.Any(o => Paths.Equals(o.ProductPath, path)))
            {
                var roles = report.Candidates.Select(c => c.Detector).Distinct(Paths).ToArray();
                found.Add(new(next.Path, roles.Length == 1 ? roles[0] : "Ambiguous", report.Candidates, ownership));
            }
            foreach (var dir in new DirectoryInfo(next.Path).EnumerateDirectories())
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (next.Depth >= MaxDepth) { limited = true; continue; }
                queue.Enqueue((dir.FullName, next.Depth + 1));
            }
        }
        return new(path, product.Components, found.OrderBy(f => f.Path, Paths).ToArray(), limited);
    }

    public static void SetCorrection(string folder, string productPath, string correctionsPath, DiscoveryResult discovery)
    {
        var product = discovery.Entries.SingleOrDefault(e => Paths.Equals(e.Path, Full(productPath)) &&
            Eligible(e))
            ?? throw new ArgumentException("Select an unambiguous discovered product.", nameof(productPath));
        var exe = new FileInfo(product.MainExecutable ?? throw new ArgumentException("Product has no executable."));
        if (!exe.Exists) throw new FileNotFoundException("Product executable is unavailable.");
        var entry = new Correction(Full(folder), product.Path, exe.FullName, exe.Length, exe.LastWriteTimeUtc.Ticks,
            ExecutableHash(exe.FullName));
        EnsurePlainDirectory(entry.Folder);
        var path = Full(correctionsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writerLock = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        var existed = File.Exists(path);
        var original = existed ? File.ReadAllBytes(path) : null;
        var entries = ReadCorrections(path).Where(c => !Paths.Equals(c.Folder, entry.Folder)).Append(entry).ToArray();
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Corrections(1, entries));
                stream.Flush(true);
            }
            SnapshotCommit.Move(temp, path, existed, () =>
            {
                if (existed && (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(original)))
                    throw new IOException("Corrections changed while writing.");
            });
        }
        catch { File.Delete(temp); throw; }
    }

    private static (string, FolderLinkOwner[]) Owners(string path, DiscoveryResult discovery,
        Correction[] corrections, IEnumerable<PublisherAssociation>? publishers)
    {
        var correction = corrections.Where(c => Within(path, c.Folder)).OrderByDescending(c => c.Folder.Length).FirstOrDefault();
        if (correction != null)
        {
            var entry = discovery.Entries.FirstOrDefault(e => Paths.Equals(e.Path, correction.ProductPath) && Eligible(e));
            if (entry?.MainExecutable is not { } executable || !Paths.Equals(executable, correction.Executable))
                return ("UnresolvedCorrection", []);
            var file = new FileInfo(executable);
            if (!file.Exists || file.Length != correction.Length || file.LastWriteTimeUtc.Ticks != correction.LastWriteUtcTicks ||
                correction.Sha256 == null)
                return ("UnresolvedCorrection", []);
            try
            {
                if (!Paths.Equals(ExecutableHash(executable), correction.Sha256))
                    return ("UnresolvedCorrection", []);
            }
            catch (IOException) { return ("UnresolvedCorrection", []); }
            catch (UnauthorizedAccessException) { return ("UnresolvedCorrection", []); }
            return entry == null ? ("UnresolvedCorrection", []) :
                ("Manual", [new(entry.Path, entry.Name, "Explicit user correction")]);
        }
        var inside = discovery.Entries.Where(e => Eligible(e) && Within(path, e.Path)).ToArray();
        if (inside.Length != 0)
            return (inside.Length == 1 ? "Matched" : "Ambiguous",
                inside.Select(e => new FolderLinkOwner(e.Path, e.Name, "Inside installation directory")).ToArray());

        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var matched = discovery.Entries.Where(e => Eligible(e) && segments.Any(s => Paths.Equals(s, e.Name))).ToArray();
        if (matched.Length != 0)
            return (matched.Length == 1 ? "Matched" : "Ambiguous",
                matched.Select(e => new FolderLinkOwner(e.Path, e.Name, "Exact product name in folder path")).ToArray());

        var groups = (publishers ?? []).Where(p => segments.Any(s => Paths.Equals(s, p.Publisher)))
            .GroupBy(p => p.Publisher, Paths)
            .Select(g => discovery.Entries.Where(e => Eligible(e) &&
                g.Any(p => Paths.Equals(p.ProductPath, e.Path))).ToArray())
            .Where(g => g.Length >= 2).ToArray();
        if (groups.Length == 0) return ("Unknown", []);
        var shared = groups.SelectMany(g => g).DistinctBy(e => e.Path, Paths).ToArray();
        return (groups.Length == 1 ? "Shared" : "Ambiguous",
            shared.Select(e => new FolderLinkOwner(e.Path, e.Name, "Explicit publisher association")).ToArray());
    }
    private static Correction[] ReadCorrections(string? path)
    {
        if (path == null || !File.Exists(path)) return [];
        try
        {
            using var stream = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<Corrections>(stream);
            if (data is not { Version: 1, Entries: not null } ||
                data.Entries.Any(c => c == null || string.IsNullOrWhiteSpace(c.Folder) ||
                    string.IsNullOrWhiteSpace(c.ProductPath) || !Path.IsPathFullyQualified(c.Folder) ||
                    !Path.IsPathFullyQualified(c.ProductPath) || !Paths.Equals(Full(c.Folder), c.Folder) ||
                    !Paths.Equals(Full(c.ProductPath), c.ProductPath) || string.IsNullOrWhiteSpace(c.Executable) ||
                    !Path.IsPathFullyQualified(c.Executable) || !Paths.Equals(Full(c.Executable), c.Executable) ||
                    !Within(c.Executable, c.ProductPath) || c.Length < 0 || c.LastWriteUtcTicks <= 0 ||
                    c.Sha256 != null && (c.Sha256.Length != 64 || !c.Sha256.All(Uri.IsHexDigit))) ||
                data.Entries.Select(c => c.Folder).Distinct(Paths).Count() != data.Entries.Length)
                throw new InvalidDataException("Invalid folder corrections.");
            return data.Entries;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid folder corrections JSON.", ex); }
    }

    private static bool Eligible(DiscoveryEntry entry) =>
        entry.Status != DiscoveryStatus.InsufficientEvidence && !entry.Ambiguous &&
        entry.Uncertainty == DiscoveryUncertainty.None;

    private static string ExecutableHash(string path)
    {
        for (FileSystemInfo? item = new FileInfo(path); item != null;
             item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Executable redirects are not followed.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string Full(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool Within(string path, string root) => Paths.Equals(path, root) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static void EnsurePlainDirectory(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Directory redirects are not followed.");
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Selected directory is unavailable.");
    }
}

using System.Text.RegularExpressions;
using CORE.Library;

namespace CORE.Indexing;

public sealed record StorageDirectory(string Path, long FreshKnownBytes, long StaleKnownBytes,
    int UnknownSizeFiles, int StaleUnknownSizeFiles, long CandidateKnownBytes,
    long StaleCandidateKnownBytes, int CandidateUnknownSizeFiles, int StaleCandidateUnknownSizeFiles,
    int Files, int CandidateFiles);
public sealed record StorageFileType(string Extension, long FreshKnownBytes, long StaleKnownBytes,
    int UnknownSizeFiles, int StaleUnknownSizeFiles, int Files);
public sealed record StorageCandidate(string Path, string Kind, long? SizeBytes, bool Stale);
public sealed record StorageCandidateTotal(string Kind, long FreshKnownBytes, long StaleKnownBytes,
    int UnknownSizeFiles, int StaleUnknownSizeFiles, int Files);
public sealed record StorageMapReport(string? Scope, bool CoveredByRoot, DateTimeOffset RefreshedUtc,
    long TotalKnownBytes, long FreshKnownBytes, long StaleKnownBytes, int UnknownSizeFiles,
    int StaleUnknownSizeFiles, long? SafeRemovalBytes, int Files, int CandidateFiles, long CandidateKnownBytes,
    long StaleCandidateKnownBytes, int CandidateUnknownSizeFiles, int StaleCandidateUnknownSizeFiles,
    StorageDirectory[] Directories, StorageFileType[] Types, StorageCandidateTotal[] CandidateTotals,
    StorageCandidate[] Candidates, bool CandidateSamplesTruncated, IndexIssue[] Issues);

/// <summary>Logical sizes from a saved index. Candidate names never establish safe removal.</summary>
public static class StorageMap
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> PersonalFolders = new(Paths)
    {
        "Documents", "My Documents", "Desktop", "Downloads", "Pictures", "Music", "Videos",
        "Saves", "Save", "SaveGames", "Save Games", "Saved Games", "Saved", "Profiles", "UserData"
    };
    private static readonly HashSet<string> PersonalExtensions = new(Paths)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".odt", ".ods", ".odp",
        ".rtf", ".txt", ".md", ".csv", ".sav", ".save", ".savegame", ".saves"
    };
    private static readonly HashSet<string> ProtectedExtensions = new(Paths)
    {
        ".exe", ".dll", ".sys", ".msi", ".com", ".bat", ".ps1", ".zip", ".7z", ".bak", ".backup",
        ".db", ".sqlite", ".sqlite3", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".config",
        ".mp4", ".mp3", ".wav", ".mkv", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".svg"
    };
    private static readonly Regex LogName = new(@"\.log(?:\.(?:[0-9][0-9._-]*)(?:\.gz)?|\.gz)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class Totals
    {
        public long Fresh, Stale;
        public int Unknown, StaleUnknown, Files;
        public void Add(IndexEntry entry)
        {
            checked
            {
                Files++;
                if (entry.SizeBytes is not { } size)
                {
                    if (entry.Stale) StaleUnknown++; else Unknown++;
                }
                else if (entry.Stale) Stale += size;
                else Fresh += size;
            }
        }
    }

    private sealed class DirectoryTotals
    {
        public readonly Totals All = new();
        public readonly Totals Candidates = new();
    }

    public static StorageMapReport Build(PathIndexDocument index, string? installationPath = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        var scope = installationPath == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationPath));
        bool InScope(string path) => scope == null || Within(scope, path);
        var scoped = scope == null ? null : LibraryIndex.SearchInstallation(index, scope, "", IndexSearchMode.Path);
        var covered = scoped?.CoveredByRoot ?? index.Roots.Length > 0;
        var all = new Totals();
        var dirs = new Dictionary<string, DirectoryTotals>(Paths);
        var types = new Dictionary<string, Totals>(Paths);
        var kinds = new Dictionary<string, Totals>(Paths);
        var candidates = new List<StorageCandidate>();
        var candidateAll = new Totals();
        foreach (var directory in (scoped?.Entries ?? index.Entries).Where(e => e.IsDirectory && InScope(e.Path)))
            dirs.TryAdd(directory.Path, new());
        foreach (var entry in (scoped?.Entries ?? index.Entries).Where(e => !e.IsDirectory && InScope(e.Path)))
        {
            if (entry.SizeBytes is < 0) throw new InvalidDataException("Negative logical file size.");
            all.Add(entry);
            var name = Path.GetFileName(entry.Path);
            var kind = CandidateKind(entry.Path, name);
            var extension = LogName.IsMatch(name) ? ".log" : Path.GetExtension(name).ToLowerInvariant();
            if (extension.Length == 0) extension = "(none)";
            if (!types.TryGetValue(extension, out var type)) types.Add(extension, type = new());
            type.Add(entry);
            if (kind != null)
            {
                candidateAll.Add(entry);
                if (!kinds.TryGetValue(kind, out var total)) kinds.Add(kind, total = new());
                total.Add(entry);
                candidates.Add(new(entry.Path, kind, entry.SizeBytes, entry.Stale));
            }
            var parent = Path.GetDirectoryName(entry.Path);
            while (parent != null && InScope(parent) && index.Roots.Any(root => Within(root, parent)))
            {
                if (!dirs.TryGetValue(parent, out var directory)) dirs.Add(parent, directory = new());
                directory.All.Add(entry);
                if (kind != null) directory.Candidates.Add(entry);
                parent = Path.GetDirectoryName(parent);
            }
        }
        var directories = dirs.Select(p => new StorageDirectory(p.Key, p.Value.All.Fresh, p.Value.All.Stale,
                p.Value.All.Unknown, p.Value.All.StaleUnknown, p.Value.Candidates.Fresh,
                p.Value.Candidates.Stale, p.Value.Candidates.Unknown, p.Value.Candidates.StaleUnknown,
                p.Value.All.Files, p.Value.Candidates.Files))
            .OrderByDescending(d => d.FreshKnownBytes).ThenByDescending(d => d.CandidateKnownBytes)
            .ThenBy(d => d.Path, Paths).ToArray();
        return new(scope, covered, index.RefreshedUtc, checked(all.Fresh + all.Stale), all.Fresh, all.Stale,
            all.Unknown, all.StaleUnknown, null, all.Files, candidateAll.Files, candidateAll.Fresh, candidateAll.Stale,
            candidateAll.Unknown, candidateAll.StaleUnknown, directories,
            types.Select(p => new StorageFileType(p.Key, p.Value.Fresh, p.Value.Stale, p.Value.Unknown,
                    p.Value.StaleUnknown, p.Value.Files)).OrderByDescending(t => t.FreshKnownBytes)
                .ThenBy(t => t.Extension, Paths).ToArray(),
            kinds.Select(p => new StorageCandidateTotal(p.Key, p.Value.Fresh, p.Value.Stale, p.Value.Unknown,
                    p.Value.StaleUnknown, p.Value.Files)).OrderBy(k => k.Kind, Paths).ToArray(),
            candidates.OrderBy(c => c.Stale).ThenByDescending(c => c.SizeBytes ?? -1)
                .ThenBy(c => c.Path, Paths).Take(100).ToArray(),
            candidates.Count > 100,
            scoped?.Issues ?? index.Issues);
    }

    internal static string? CandidateKind(string path, string name)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(PersonalFolders.Contains) || name.Split('.').Skip(1)
            .Any(p => PersonalExtensions.Contains("." + p) || ProtectedExtensions.Contains("." + p))) return null;
        if (LogName.IsMatch(name)) return "Log";
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase)) return "Temporary";
        if (segments.SkipLast(1).Any(s => Paths.Equals(s, "Cache") || Paths.Equals(s, "Caches") ||
                                          Paths.Equals(s, "Temp") || Paths.Equals(s, "Tmp")))
            return "CacheOrTemporary";
        return null;
    }

    private static bool Within(string root, string path) => Paths.Equals(root, path) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}

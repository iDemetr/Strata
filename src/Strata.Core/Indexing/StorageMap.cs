using CORE.Plugins.Configuration;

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

    public static StorageMapReport Build(PathIndexDocument index, string? installationPath = null) =>
        Build(index, installationPath, PluginSettings.Current.StorageRoles);

    public static StorageMapReport Build(PathIndexDocument index, string? installationPath, StorageRoleSettings rules)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(rules);
        var scope = installationPath == null ? null : PathIndex.ResolveSavedScope(index,
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationPath)));
        return BuildResolved(index, scope, rules);
    }

    internal static StorageMapReport BuildResolved(PathIndexDocument index, string? scope) =>
        BuildResolved(index, scope, PluginSettings.Current.StorageRoles);

    private static StorageMapReport BuildResolved(PathIndexDocument index, string? scope, StorageRoleSettings rules)
    {
        bool InScope(string path) => scope == null || Within(scope, path);
        var covered = scope == null ? index.Roots.Length > 0 : index.Roots.Any(root => Within(root, scope));
        var all = new Totals();
        var dirs = new Dictionary<string, DirectoryTotals>(Paths);
        var types = new Dictionary<string, Totals>(Paths);
        var kinds = new Dictionary<string, Totals>(Paths);
        var candidates = new List<StorageCandidate>();
        var candidateAll = new Totals();
        foreach (var directory in index.Entries.Where(e => e.IsDirectory && InScope(e.Path)))
            dirs.TryAdd(directory.Path, new());
        foreach (var entry in index.Entries.Where(e => !e.IsDirectory && InScope(e.Path)))
        {
            if (entry.SizeBytes is < 0) throw new InvalidDataException("Negative logical file size.");
            all.Add(entry);
            var name = Path.GetFileName(entry.Path);
            var logExtension = StorageRoles.LogExtension(name, rules);
            var kind = CandidateKind(entry.Path, name, rules, logExtension);
            var extension = (logExtension ?? Path.GetExtension(name)).ToLowerInvariant();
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
            scope == null ? index.Issues : index.Issues.Where(i => Within(scope, i.Path) || Within(i.Path, scope)).ToArray());
    }

    internal static string? CandidateKind(string path, string name) =>
        CandidateKind(path, name, PluginSettings.Current.StorageRoles);

    internal static string? CandidateKind(string path, string name, StorageRoleSettings rules) =>
        CandidateKind(path, name, rules, StorageRoles.LogExtension(name, rules));

    private static string? CandidateKind(string path, string name, StorageRoleSettings rules, string? logExtension)
    {
        if (StorageRoles.IsProtected(path, name, rules)) return null;
        if (logExtension != null) return "Log";
        if (rules.TempExtensions.Contains(Path.GetExtension(name))) return "Temporary";
        if (StorageRoles.HasCacheOrTempFolder(path, rules))
            return "CacheOrTemporary";
        return null;
    }

    private static bool Within(string root, string path) => Paths.Equals(root, path) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}

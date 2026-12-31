using CORE.Indexing;
using CORE.Plugins.Monitoring;

namespace CORE.Library;

/// <summary>Search results within a selected installation's path, without probing the filesystem.</summary>
public sealed record InstallationIndexSearch(string Scope, bool CoveredByRoot, IndexEntry[] Entries, IndexIssue[] Issues)
{
    public string Coverage { get; init; } = "Unknown";
    public DateTimeOffset RefreshedUtc { get; init; }
    public bool ScopeObserved { get; init; }
    public long StaleEntries { get; init; }
    public string[] PathGaps { get; init; } = [];
    public MonitorGap[] MonitorGaps { get; init; } = [];
}

public static class LibraryIndex
{
    /// <summary>Path containment does not establish ownership of a result.</summary>
    public static InstallationIndexSearch SearchInstallation(PathIndexDocument index, string installationPath,
        string query, IndexSearchMode mode = IndexSearchMode.Name)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(installationPath);
        var scope = PathIndex.ResolveSavedScope(index, Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationPath)));
        return PathIndex.SearchScopedEntries(index, index.Entries, scope, query, mode);
    }
}

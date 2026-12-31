using CORE.Indexing;

namespace CORE.Library;

/// <summary>Search results within a selected installation's path, without probing the filesystem.</summary>
public sealed record InstallationIndexSearch(string Scope, bool CoveredByRoot, IndexEntry[] Entries, IndexIssue[] Issues);

public static class LibraryIndex
{
    /// <summary>Path containment does not establish ownership of a result.</summary>
    public static InstallationIndexSearch SearchInstallation(PathIndexDocument index, string installationPath,
        string query, IndexSearchMode mode = IndexSearchMode.Name)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(installationPath);
        var scope = PathIndex.ResolveSavedScope(index, Path.TrimEndingDirectorySeparator(Path.GetFullPath(installationPath)));
        var entries = PathIndex.Search(index, query, mode).Where(e => Within(scope, e.Path)).ToArray();
        var issues = index.Issues.Where(i => Within(scope, i.Path) || Within(i.Path, scope)).ToArray();
        return new(scope, index.Roots.Any(root => Within(root, scope)), entries, issues);
    }

    private static bool Within(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".." && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }
}

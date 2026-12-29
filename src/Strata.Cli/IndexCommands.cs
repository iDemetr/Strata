using CORE.Indexing;
using CORE.Library;

internal static class IndexCommands
{
    internal const string Help = """
      index build <json> <root> [--root <root> ...]
      index search <json> <query> [--name|--path] [--installation <folder>]
      index status <json>
    """;

    internal static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "index") return false;
        switch (args)
        {
            case ["index", "build", var file, var root, .. var options]:
                var roots = new List<string> { root };
                for (var i = 0; i < options.Length; i += 2)
                {
                    if (options[i] != "--root" || i + 1 >= options.Length ||
                        options[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(Help);
                    roots.Add(options[i + 1]);
                }
                PrintStatus(PathIndex.Refresh(file, roots));
                break;
            case ["index", "search", var file, var query, .. var options]:
                var mode = IndexSearchMode.Name;
                string? installation = null;
                var modeSet = false;
                for (var i = 0; i < options.Length; i++)
                {
                    if (options[i] is "--name" or "--path" && !modeSet)
                    {
                        mode = options[i] == "--name" ? IndexSearchMode.Name : IndexSearchMode.Path;
                        modeSet = true;
                    }
                    else if (options[i] == "--installation" && installation == null && i + 1 < options.Length &&
                             !options[i + 1].StartsWith("--", StringComparison.Ordinal))
                        installation = options[++i];
                    else throw new ArgumentException(Help);
                }
                var index = PathIndex.Load(file);
                if (installation == null)
                {
                    PrintEntries(PathIndex.Search(index, query, mode));
                    PrintIssues(index.Issues);
                }
                else
                {
                    var result = LibraryIndex.SearchInstallation(index, installation, query, mode);
                    Console.WriteLine($"Scope: {result.Scope} | Covered by selected root: {result.CoveredByRoot}");
                    PrintEntries(result.Entries);
                    PrintIssues(result.Issues);
                }
                break;
            case ["index", "status", var file]:
                PrintStatus(PathIndex.Load(file));
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    private static void PrintStatus(PathIndexDocument index)
    {
        Console.WriteLine($"Refreshed: {index.RefreshedUtc:O} | Entries: {index.Entries.Length} | " +
                          $"Stale: {index.Entries.Count(e => e.Stale)}");
        foreach (var root in index.Roots) Console.WriteLine($"Root: {root}");
        PrintIssues(index.Issues);
    }

    private static void PrintEntries(IEnumerable<IndexEntry> entries)
    {
        foreach (var entry in entries)
            Console.WriteLine($"{(entry.IsDirectory ? "Directory" : "File")} | " +
                              $"{(entry.Stale ? "stale" : "observed")} | {entry.LastSeenUtc:O} | {entry.Path}");
    }

    private static void PrintIssues(IEnumerable<IndexIssue> issues)
    {
        foreach (var issue in issues) Console.Error.WriteLine($"Coverage issue: {issue.Path} | {issue.Reason}");
    }
}

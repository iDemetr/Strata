using CORE.Indexing;
using CORE.Library;
using CORE.History;
using System.Text.Json;

internal static class IndexCommands
{
    internal const string Help = """
      index build <json> <root> [--root <root> ...]
      index build <json> --all-volumes
      index search <json> <query> [--name|--path] [--installation <folder>]
      index status <json>
      index recommend <json> <indexed-folder>
      index map <json> [--installation <folder>]
      index applications <json> <history>
    """;

    internal static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "index") return false;
        if (IndexChangeCommands.Run(args)) return true;
        if (IndexJournalCommands.Run(args)) return true;
        if (ReviewCommands.Run(args)) return true;
        switch (args)
        {
            case ["index", "recommend", var file, var folder]:
                BrowseCommands.PrintRanking(Console.Out, IndexedRecognition.Recommend(PathIndex.Load(file), folder));
                break;
            case ["index", "build", var file, "--all-volumes"]:
                PrintStatus(PathIndex.RefreshAllVolumes(file));
                break;
            case ["index", "build", var file, var root, .. var options]:
                if (root.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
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
            case ["index", "map", _] or ["index", "map", _, "--installation", _]:
                var report = StorageMap.Build(PathIndex.Load(args[2]), args.Length == 5 ? args[4] : null);
                Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "applications", var indexPath, var historyPath]:
                var applications = ApplicationStorage.Build(PathIndex.Load(indexPath),
                    CollectionHistory.LatestReviewObservations(historyPath));
                Console.WriteLine(JsonSerializer.Serialize(applications, new JsonSerializerOptions { WriteIndented = true }));
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    private static void PrintStatus(PathIndexDocument index)
    {
        Console.WriteLine($"Refreshed: {index.RefreshedUtc:O} | Entries: {index.Entries.Length} | " +
                          $"Stale: {index.Entries.Count(e => e.Stale)} | All volumes: {index.AllVolumes}");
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

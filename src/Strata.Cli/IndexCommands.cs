using CORE.Indexing;
using CORE.Library;
using CORE.History;
using System.Globalization;
using System.Text.Json;

internal static class IndexCommands
{
    internal const string Help = """
      index build <database> <root> [--root <root> ...] [--metadata] [--progress]
      index volumes [--summary]
      index build <database> --all-volumes [--progress]
      index import <legacy-json> <new-database>
      index enrich <database> <absolute-exe-or-lnk> [...]
      index search <index> <query> [--name|--path] [--installation <folder>]
      index status <index>
      index coverage <index> [--path <absolute>]
      index role <absolute-file-path>
      index evidence <index> <query>
      index corroborate <index> <sources-json> [--registry]
      index recommend <index> <indexed-folder>
      index recommendations <database> [<absolute-folder> ...]
      index map <index> [--installation <folder>]
      index page <index> <absolute-directory> [--query text] [--freshness all|fresh|stale] [--limit N] [--offset N]
      index unknown <index> <absolute-directory> [--limit <positive-integer>]
      index applications <index> <history>
      index data <index> <absolute-path> <evidence-json>
      index discover-data <index> [--files] [--installation <id>] [--pick <absolute-file> ...]
      index suggest <index> <installation-id> [--evidence <json>] [--catalog <json>] [--selections <json>] [--pick <absolute-path> ...]
      index continuity <index> <absolute-directory> <observations-json>
    """;

    internal static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "index") return false;
        if (VolumePreviewCommands.Run(args)) return true;
        if (UnconventionalCommands.Run(args)) return true;
        if (IndexChangeCommands.Run(args)) return true;
        if (IndexJournalCommands.Run(args)) return true;
        if (ReviewCommands.Run(args)) return true;
        if (ProductDataCommands.Run(args)) return true;
        if (DiscoverDataCommands.Run(args)) return true;
        if (SuggestCommands.Run(args)) return true;
        if (ContinuityCommands.Run(args)) return true;
        switch (args)
        {
            case ["index", "coverage", _] or ["index", "coverage", _, "--path", _]:
                Console.WriteLine(JsonSerializer.Serialize(PathIndex.Coverage(args[2], args.Length == 5 ? args[4] : null),
                    new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "role", var file]:
                if (!Path.IsPathFullyQualified(file)) throw new ArgumentException("Select an absolute file path.");
                Console.WriteLine(JsonSerializer.Serialize(StorageRoles.Explain(file),
                    new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "enrich", var file, .. var inputs]:
                PrintStatus(PathIndex.EnrichFiles(file, inputs));
                break;
            case ["index", "import", var source, var destination]:
                PrintStatus(PathIndex.ImportJson(source, destination));
                break;
            case ["index", "evidence", var file, var query]:
                var evidence = PathIndex.FileEvidence(file, query, out var coverage);
                foreach (var item in evidence)
                {
                    Console.WriteLine($"{item.Path} | {item.Status}");
                    foreach (var reason in item.Reasons) Console.WriteLine($"  {reason}");
                }
                PrintIssues(coverage);
                break;
            case ["index", "recommend", var file, var folder]:
                BrowseCommands.PrintRanking(Console.Out, IndexedRecognition.Recommend(PathIndex.Load(file), folder));
                break;
            case ["index", "recommendations", var database, .. var folders]:
                if (string.IsNullOrWhiteSpace(database) || database.StartsWith("--", StringComparison.Ordinal) ||
                    folders.Any(folder => string.IsNullOrWhiteSpace(folder) ||
                        folder.StartsWith("--", StringComparison.Ordinal) || !Path.IsPathFullyQualified(folder)))
                    throw new ArgumentException("index recommendations <database> [<absolute-folder> ...]");
                var recommendations = IndexedRecognition.RecommendAll(PathIndex.Load(database), folders);
                Console.WriteLine(JsonSerializer.Serialize(recommendations, new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "build", var file, "--all-volumes", .. var volumeOptions]:
                if (volumeOptions.Length > 1 || volumeOptions.Length == 1 && volumeOptions[0] != "--progress")
                    throw new ArgumentException(Help);
                RunBuild(volumeOptions.Length == 1, (report, token) => PathIndex.RefreshAllVolumes(file, report, token));
                break;
            case ["index", "build", var file, var root, .. var options]:
                if (root.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
                var roots = new List<string> { root };
                var metadata = false;
                var progress = false;
                for (var i = 0; i < options.Length; i++)
                {
                    if (options[i] == "--metadata" && !metadata) { metadata = true; continue; }
                    if (options[i] == "--progress" && !progress) { progress = true; continue; }
                    if (options[i] != "--root" || i + 1 >= options.Length ||
                        options[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(Help);
                    roots.Add(options[++i]);
                }
                RunBuild(progress, (report, token) => PathIndex.Refresh(file, roots, metadata, report, token));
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
                if (installation == null)
                {
                    PrintEntries(PathIndex.SearchFile(file, query, mode, out var issues));
                    PrintIssues(issues);
                }
                else
                {
                    var result = PathIndex.SearchInstallation(file, installation, query, mode);
                    Console.WriteLine($"Scope: {result.Scope} | Covered by selected root: {result.CoveredByRoot}");
                    Console.WriteLine($"Coverage: {result.Coverage} | Snapshot: {result.RefreshedUtc:O} | " +
                        $"Scope observed: {result.ScopeObserved} | Stale entries in scope: {result.StaleEntries}");
                    PrintEntries(result.Entries);
                    PrintIssues(result.Issues);
                    foreach (var gap in result.PathGaps.Except(result.Issues.Select(i => i.Path), StringComparer.OrdinalIgnoreCase))
                        Console.Error.WriteLine($"No saved observation: {gap}");
                    foreach (var gap in result.MonitorGaps)
                        Console.Error.WriteLine($"Monitoring gap: {gap.Root} | {gap.FromUtc:O} to {gap.UntilUtc:O} | {gap.Reason}");
                }
                break;
            case ["index", "status", var file]:
                var status = PathIndex.Status(file);
                PrintStatus(status.Header, status.Count, status.Stale);
                break;
            case ["index", "map", _] or ["index", "map", _, "--installation", _]:
                var report = args.Length == 5 ? PathIndex.ScopedStorageMap(args[2], args[4]) : StorageMap.Build(PathIndex.Load(args[2]));
                Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "page", var file, var directory, .. var pageOptions]:
                string? pageQuery = null;
                var freshness = IndexFreshness.All;
                var pageLimit = 100;
                var pageOffset = 0;
                var used = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < pageOptions.Length; i++)
                {
                    var option = pageOptions[i];
                    if (!used.Add(option) || ++i >= pageOptions.Length) throw new ArgumentException(Help);
                    var value = pageOptions[i];
                    if (option == "--query") pageQuery = value;
                    else if (option == "--freshness")
                        freshness = value switch
                        {
                            "all" => IndexFreshness.All,
                            "fresh" => IndexFreshness.Fresh,
                            "stale" => IndexFreshness.Stale,
                            _ => throw new ArgumentException(Help)
                        };
                    else if (option == "--limit" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var l))
                        pageLimit = l;
                    else if (option == "--offset" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var o))
                        pageOffset = o;
                    else throw new ArgumentException(Help);
                }
                Console.WriteLine(JsonSerializer.Serialize(PathIndex.ScopedPage(file, directory, pageQuery, pageLimit, pageOffset, freshness),
                    new JsonSerializerOptions { WriteIndented = true }));
                break;
            case ["index", "unknown", _, _] or ["index", "unknown", _, _, "--limit", _]:
                var scope = args[3];
                if (!Path.IsPathFullyQualified(scope)) throw new ArgumentException("Select an absolute directory path.");
                var limit = 20;
                if (args.Length == 6 && (!int.TryParse(args[5], NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit <= 0))
                    throw new ArgumentException("The limit must be a positive integer.");
                var unknown = PathIndex.UnknownStorage(args[2], scope, limit);
                Console.WriteLine(JsonSerializer.Serialize(unknown, new JsonSerializerOptions { WriteIndented = true }));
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

    private static void RunBuild(bool showProgress,
        Func<Action<PathIndexProgress>?, CancellationToken, PathIndexDocument> build)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            Action<PathIndexProgress>? report = showProgress ? p => Console.Error.WriteLine(
                $"Index {p.Phase} | directories={p.Directories} files={p.Files} issues={p.Issues} " +
                $"loaded={p.LoadedEntries} saved={p.SavedEntries} elapsed={p.Elapsed:c}") : null;
            PrintStatus(build(report, cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Index build canceled. The previous index was preserved.");
            Environment.ExitCode = 130;
        }
        finally { Console.CancelKeyPress -= handler; }
    }

    private static void PrintStatus(PathIndexDocument index, long? count = null, long? stale = null)
    {
        Console.WriteLine($"Refreshed: {index.RefreshedUtc:O} | Entries: {count ?? index.Entries.Length} | " +
                          $"Stale: {stale ?? index.Entries.Count(e => e.Stale)} | All volumes: {index.AllVolumes}");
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

internal static class VolumePreviewCommands
{
    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "volumes") return false;
        if (args.Length != 2 && !(args.Length == 3 && args[2] == "--summary"))
            throw new ArgumentException("index volumes [--summary]");

        var observedUtc = DateTimeOffset.UtcNow;
        var observation = new WindowsVolumeTopologySource().Enumerate(observedUtc);
        var available = observation.Volumes.Count(v => v.Available && v.Mounts.Length > 0);
        if (args.Length == 3)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Volumes = observation.Volumes.Length,
                Available = available,
                Unavailable = observation.Volumes.Length - available,
                Mounts = observation.Volumes.Sum(v => v.Mounts.Length),
                Failures = observation.Failures.Length
            }));
        }
        else
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Scope = "Volume topology only",
                Status = "Directories and files not scanned; nothing saved",
                ObservedUtc = observedUtc,
                observation.Volumes,
                observation.Failures
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        return true;
    }
}

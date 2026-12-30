using CORE.History;
using CORE.Indexing;

internal static class ReviewCommands
{
    internal const string Help = """
      index review build <review-json> <index-json> [--history <history-json>]
      index review query <review-json> <text> [--installation <id>] [--unresolved] [--reason <reason>]
      index review status <review-json>
      index review owners <review-json>
    """;

    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "review") return false;
        switch (args)
        {
            case ["index", "review", "build", var output, var input]:
                Build(output, input, null);
                break;
            case ["index", "review", "build", var output, var input, "--history", var history]:
                Build(output, input, history);
                break;
            case ["index", "review", "query", var file, var query, .. var options]:
                string? id = null, reason = null;
                var unresolved = false;
                for (var i = 0; i < options.Length; i++)
                {
                    switch (options[i])
                    {
                        case "--unresolved" when !unresolved: unresolved = true; break;
                        case "--installation" when id == null && i + 1 < options.Length:
                            if (!Guid.TryParse(options[++i], out var guid) || guid == Guid.Empty)
                                throw new ArgumentException("Expected an installation ID.");
                            id = guid.ToString("N");
                            break;
                        case "--reason" when reason == null && i + 1 < options.Length:
                            reason = options[++i];
                            if (reason.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
                            break;
                        default: throw new ArgumentException(Help);
                    }
                }
                Print(DirectoryReview.Query(DirectoryReview.Load(file), query, id, unresolved, reason));
                break;
            case ["index", "review", "status", var file]:
                Status(DirectoryReview.Load(file));
                break;
            case ["index", "review", "owners", var file]:
                var review = DirectoryReview.Load(file);
                var scopes = review.Scopes.ToLookup(s => s.InstallationId, StringComparer.OrdinalIgnoreCase);
                foreach (var owner in review.Installations)
                {
                    Console.WriteLine($"{owner.Id} | {(owner.Confirmed ? "Catalog" : "Tentative")} | {owner.Name} | {owner.Path}");
                    foreach (var scope in scopes[owner.Id])
                        Console.WriteLine($"  {scope.Kind} | {scope.Path} | {scope.Role}");
                }
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    private static void Build(string output, string input, string? history)
    {
        var index = PathIndex.Load(input);
        var snapshot = history == null ? null : CollectionHistory.LatestReviewObservations(history);
        var review = DirectoryReview.Build(index, snapshot?.Installations, snapshot?.CapturedAtUtc);
        DirectoryReview.Save(output, review);
        Status(review);
    }

    private static void Status(DirectoryReviewDocument review)
    {
        var s = review.Statistics;
        Console.WriteLine($"Index: {review.IndexRefreshedUtc:O} | Catalog snapshot: {review.CatalogCapturedUtc:O}");
        Console.WriteLine($"Directories: {s.Directories} | Unknown: {s.Unknown} | Shared: {s.Shared} | " +
            $"Ambiguous: {s.Ambiguous} | Stale: {s.Stale} | Coverage issues: {s.CoverageIssues} | Executable hints: {s.ExecutableHints}");
    }

    private static void Print(IEnumerable<ReviewDirectory> directories)
    {
        foreach (var directory in directories)
        {
            Console.WriteLine($"{directory.Path} | {string.Join(", ", directory.Reasons)}");
            foreach (var match in directory.Matches)
                Console.WriteLine($"  {match.InstallationId} | {match.Kind} | {match.Scope} | {match.Role}");
            if (directory.Recognition is { } recognition)
            {
                Console.WriteLine($"  Indexed recognition: {recognition.Classification} | {recognition.Status} | " +
                    $"{recognition.Uncertainty} | {recognition.Disposition}");
                foreach (var reason in recognition.Reasons) Console.WriteLine($"  Reason: {reason}");
                foreach (var executable in recognition.Executables)
                    Console.WriteLine($"  {executable.Role} | {executable.Path} | {string.Join(" ", executable.Evidence)}");
            }
            foreach (var evidence in directory.Evidence) Console.WriteLine($"  Evidence: {evidence}");
        }
    }
}

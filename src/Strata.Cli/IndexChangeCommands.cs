using CORE.Indexing;

internal static class IndexChangeCommands
{
    internal const string Help = "index apply <index> <events-json>";

    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "apply") return false;
        if (args is not ["index", "apply", var index, var events]) throw new ArgumentException(Help);
        var result = PathIndex.ApplyFileSummary(index, events);
        Console.WriteLine($"Index updated: {result.AppliedChanges} changes, {result.CoverageIssues} coverage issues.");
        return true;
    }
}

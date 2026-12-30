using CORE.Indexing;
using System.Text.Json;

internal static class ContinuityCommands
{
    internal const string Help = "index continuity <index> <absolute-directory> <observations-json>";

    internal static bool Run(string[] args, TextWriter? outputWriter = null)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "continuity") return false;
        if (args is not ["index", "continuity", var index, var scope, var observations])
            throw new ArgumentException(Help);
        var report = PathIndex.ReplayContinuityFile(index, scope, observations);
        var projection = new
        {
            report.Projection.RefreshedUtc,
            report.Projection.Entries,
            report.Projection.Issues,
            report.Projection.Journal
        };
        var output = new
        {
            Projection = projection,
            report.Scopes,
            report.Gaps,
            report.HistoryPolicy,
            report.ThroughUtc,
            report.RetainedJournal
        };
        (outputWriter ?? Console.Out).WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }
}

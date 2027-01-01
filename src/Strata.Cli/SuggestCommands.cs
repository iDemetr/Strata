using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;

internal sealed record SuggestPreview(DataRecognitionReport Report, ResourceSelection? Selection);

internal static class SuggestCommands
{
    internal const string Help = "index suggest <index> <installation-id> [--evidence <json>] [--catalog <json>] [--selections <json>] [--pick <absolute-path> ...]";
    private const int MaxJsonBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Output = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // This seam projects saved observations only. Paths are matched against the
    // suggestions from this same graph because generated resource IDs are local
    // to the projection.
    internal static SuggestPreview Preview(ModuleRegistry modules, PathIndexDocument index,
        string installationId, ProductDataEvidence? evidence = null, ProductCatalog? catalog = null,
        UserSelections? selections = null, string[]? picks = null)
    {
        var graph = PathIndex.ProjectRecognitionGraph(index, installationId, modules, catalog, evidence, selections);
        return Preview(graph, installationId, picks);
    }

    private static SuggestPreview Preview(EntityGraph graph, string installationId, string[]? picks)
    {
        var report = DataRecognition.Suggest(graph, installationId);
        if (picks is not { Length: > 0 }) return new(report, null);
        var byPath = report.Groups.ToLookup(g => g.Path, StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>();
        foreach (var path in picks)
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
                !string.Equals(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Picks must be canonical absolute local paths.");
            var matches = byPath[path].ToArray();
            if (matches.Length != 1) throw new ArgumentException($"Pick is absent or ambiguous in this report: {path}");
            ids.Add(matches[0].ResourceId);
        }
        return new(report, DataRecognition.Choose(graph, ids.Distinct().ToArray()));
    }

    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "suggest") return false;
        if (args.Length < 4) throw new ArgumentException(Help);
        string? evidence = null, catalog = null, selections = null;
        var picks = new List<string>();
        for (var i = 4; i < args.Length; i++)
        {
            var option = args[i];
            if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) ||
                args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
            switch (option)
            {
                case "--evidence" when evidence == null: evidence = args[i]; break;
                case "--catalog" when catalog == null: catalog = args[i]; break;
                case "--selections" when selections == null: selections = args[i]; break;
                case "--pick": picks.Add(args[i]); break;
                default: throw new ArgumentException(Help);
            }
        }

        var supplied = evidence == null ? null : ProductDataCommands.ReadEvidence(evidence);
        var selected = selections == null ? null : UserSelections.Parse(ReadBytes(selections));
        var cards = catalog == null ? null : CatalogStore.ReadCatalog(catalog);
        // Read a bounded projection of the saved index. Indexed paths are never opened.
        var graph = PathIndex.ReadRecognitionGraph(args[2], args[3], ModuleRegistry.CreateBundled(), cards, supplied, selected);
        var result = Preview(graph, args[3], [.. picks]);
        Console.WriteLine(JsonSerializer.Serialize(result, Output));
        return true;
    }

    internal static byte[] ReadBytes(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxJsonBytes) throw new ArgumentException("JSON exceeds the size limit.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException("JSON changed while reading.");
        return bytes;
    }
}

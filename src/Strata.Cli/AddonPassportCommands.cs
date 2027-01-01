using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Entities;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;

internal static class AddonPassportCommands
{
    internal sealed record Access(Func<string, Guid, InstallationPassport> ReadPassport,
        Func<string, string, Guid, ModuleRegistry, string?, EntityGraph> ReadGraph,
        Action<string, Guid, EntityGraph, bool> SaveNames);

    private static readonly Access Live = new(CollectionHistory.ShowPassport,
        (index, catalog, id, modules, evidence) =>
        {
            var cards = CatalogStore.ReadCatalog(catalog);
            var supplied = evidence == null ? null : ProductDataCommands.ReadEvidence(evidence);
            return PathIndex.ReadRecognitionGraph(index, $"copy:{id:N}", modules, cards, supplied);
        }, CollectionHistory.SaveAddonNames);

    internal const string Help = """
      passport addons <history> <id> <index> --catalog <json> [--evidence <json>] [--disable <module> ...]
      passport addons <history> <id> <index> --catalog <json> [options] --save-names --confirm
      passport addons <history> <id> <index> --catalog <json> [options] --pick <absolute-file> ...
      Names are saved only with confirmation. File picks produce a preview only.
      """;

    internal static bool Run(string[] args) => Run(args, Live);

    internal static bool Run(string[] args, Access access, TextWriter? output = null)
    {
        output ??= Console.Out;
        if (args.Length < 2 || args[0] != "passport" || args[1] != "addons") return false;
        if (args.Length < 6 || !Guid.TryParse(args[3], out var id) || id == Guid.Empty)
            throw new ArgumentException(Help);
        string? catalog = null, evidence = null;
        var disabled = new List<string>();
        var picks = new List<string>();
        bool save = false, confirm = false;
        for (int i = 5; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--save-names" when !save: save = true; break;
                case "--confirm" when !confirm: confirm = true; break;
                case "--catalog" when catalog == null: catalog = IndexPluginOptions.ReadValue(args, ref i); break;
                case "--evidence" when evidence == null: evidence = IndexPluginOptions.ReadValue(args, ref i); break;
                case "--disable": disabled.Add(IndexPluginOptions.ReadValue(args, ref i)); break;
                case "--pick": picks.Add(IndexPluginOptions.ReadValue(args, ref i)); break;
                default: throw new ArgumentException(Help);
            }
        }
        if (catalog == null || save != confirm || save && picks.Count > 0) throw new ArgumentException(Help);
        var passport = access.ReadPassport(args[2], id);
        if (passport.CatalogId == null) throw new ArgumentException("Select a catalog copy.");
        if (picks.Count > 0 && !passport.InLatestSnapshot)
            throw new InvalidOperationException("File preview requires a currently observed catalog copy.");
        var modules = ModuleRegistry.CreateBundled();
        IndexPluginOptions.Apply(modules, [], disabled);
        var graph = access.ReadGraph(args[4], catalog, id, modules, evidence);
        var addons = AddonPassport.Project(graph, id);
        if (save)
        {
            access.SaveNames(args[2], id, graph, true);
            output.WriteLine("Add-on names retained. No files selected.");
            return true;
        }
        if (picks.Count > 0)
        {
            var allowed = addons.SelectMany(a => a.FileIds).Distinct().Select(key => graph.Nodes[key]).ToArray();
            var keys = picks.Select(path =>
            {
                if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Pick an absolute file path.");
                var match = allowed.SingleOrDefault(n => string.Equals(n.Resource!.Location, path, StringComparison.OrdinalIgnoreCase));
                return match?.Id ?? throw new ArgumentException("Picked file is not an associated candidate.");
            }).ToArray();
            var selection = AddonPassport.ChooseFiles(graph, id, keys);
            // Preserve the ResourceSelection JSON fields while exposing the evidence for the picks.
            var preview = JsonSerializer.SerializeToNode(selection, JsonOptions)!.AsObject();
            var selected = keys.ToHashSet(StringComparer.Ordinal);
            preview["InstallationId"] = id.ToString();
            preview["Addons"] = JsonSerializer.SerializeToNode(addons
                .Select(a => a with { FileIds = a.FileIds.Where(selected.Contains).ToArray() })
                .Where(a => a.FileIds.Length > 0).ToArray(), JsonOptions);
            output.WriteLine(preview.ToJsonString(JsonOptions));
            return true;
        }
        var rows = addons.Select(a => new
        {
            a.Kind, a.Name, a.InstallationIds, a.Evidence, a.Ambiguous,
            Files = a.FileIds.Select(key => new
            {
                graph.Nodes[key].Resource, graph.Nodes[key].Facts, graph.Nodes[key].Safeguards,
                graph.Nodes[key].Origin
            }).ToArray()
        });
        output.WriteLine(JsonSerializer.Serialize(rows, JsonOptions));
        return true;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
}

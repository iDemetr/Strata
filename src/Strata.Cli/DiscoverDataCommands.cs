using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Entities;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;

internal static class DiscoverDataCommands
{
    internal const string Help = "index discover-data <index> [--catalog <json>] [--evidence <json>] [--selections <json>] [--history <json>] [--installation <id>] [--limit N] [--offset N] [--files] [--pick <absolute-file> ...] [--disable <id> ...]";
    internal static bool Run(string[] args, TextWriter? output = null)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "discover-data") return false;
        if (args.Length < 3) throw new ArgumentException(Help);
        string? catalog = null, evidence = null, selections = null, history = null, installation = null;
        int limit = 100, offset = 0;
        bool files = false;
        var picks = new List<string>();
        var disabled = new List<string>();
        for (int i = 3; i < args.Length; i++)
        {
            var option = args[i];
            if (option == "--files") { files = true; continue; }
            var value = IndexPluginOptions.ReadValue(args, ref i);
            switch (option)
            {
                case "--catalog" when catalog == null: catalog = value; break;
                case "--evidence" when evidence == null: evidence = value; break;
                case "--selections" when selections == null: selections = value; break;
                case "--history" when history == null: history = value; break;
                case "--installation" when installation == null: installation = value; break;
                case "--limit" when int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var l): limit = l; break;
                case "--offset" when int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var o): offset = o; break;
                case "--pick": picks.Add(value); break;
                case "--disable": disabled.Add(value); break;
                default: throw new ArgumentException(Help);
            }
        }
        var modules = ModuleRegistry.CreateBundled();
        IndexPluginOptions.Apply(modules, [], disabled);
        var cards = catalog == null ? null : CatalogStore.ReadCatalog(catalog);
        var supplied = evidence == null ? null : ProductDataCommands.ReadEvidence(evidence);
        var selected = selections == null ? null : UserSelections.Parse(SuggestCommands.ReadBytes(selections));
        var passports = history == null ? null : CollectionHistory.ListPassports(history);
        object result;
        if (files || picks.Count > 0)
            result = PathIndex.DiscoverDataFiles(args[2], modules, cards, supplied, selected, installation, [.. picks], limit, offset, passports);
        else
            result = PathIndex.DiscoverData(args[2], modules, cards, supplied, selected, installation, limit, offset, passports);
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        (output ?? Console.Out).WriteLine(JsonSerializer.Serialize(result, options));
        return true;
    }
}

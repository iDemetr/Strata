using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Library;

internal static class IndexedCardCommands
{
    internal const string Help = "index cards <db> [--sources <json>] [--catalog <file>] [--history <file>] [--summary] [--registry] [--pack <json> ...] [--disable <id> ...]";

    internal static bool Run(string[] args, ModuleRegistry modules, TextWriter? outputWriter = null)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "cards") return false;
        if (args.Length < 3) throw new ArgumentException(Help);
        string? sources = null, catalog = null, history = null;
        bool summary = false, registry = false;
        var seen = new HashSet<string>();
        for (int i = 3; i < args.Length; i++)
        {
            var option = args[i];
            if (!seen.Add(option)) throw new ArgumentException(Help);
            if (option == "--registry") { registry = true; continue; }
            if (option == "--summary") { summary = true; continue; }
            if (option is not ("--sources" or "--catalog" or "--history") || ++i >= args.Length ||
                args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
            switch (option)
            {
                case "--sources": sources = args[i]; break;
                case "--catalog": catalog = args[i]; break;
                case "--history": history = args[i]; break;
            }
        }
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        UnconventionalSource[] supplied = [];
        if (sources != null)
        {
            using var stream = File.OpenRead(sources);
            if (stream.Length > UnconventionalCommands.MaxInputBytes)
                throw new ArgumentException("Sources file exceeds the size limit.");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new IOException("Sources file changed during read.");
            try
            {
                supplied = JsonSerializer.Deserialize<UnconventionalSource[]>(bytes, new JsonSerializerOptions
                {
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                    AllowDuplicateProperties = false
                }) ?? throw new ArgumentException("Expected a sources array.");
                if (supplied.Length > UnconventionalEvidence.MaxSources || supplied.Any(s => s == null ||
                    !Enum.IsDefined(s.Kind) || string.IsNullOrWhiteSpace(s.SourcePath) || s.Content == null ||
                    s.Content.Length > UnconventionalEvidence.MaxContentChars || s.ObservedUtc == default))
                    throw new ArgumentException("Invalid sources.");
            }
            catch (JsonException ex) { throw new ArgumentException("Invalid sources JSON.", ex); }
        }
        var index = PathIndex.Load(args[2]);
        var report = modules.BuildIndexedCards(index, supplied,
            catalog == null ? null : CatalogStore.ReadCatalog(catalog),
            history == null ? null : CollectionHistory.ListPassports(history),
            includeRegistry: registry);
        var writer = outputWriter ?? Console.Out;
        if (summary) writer.WriteLine(JsonSerializer.Serialize(report.Statistics, json));
        else writer.WriteLine(JsonSerializer.Serialize(report, json));
        return true;
    }
}

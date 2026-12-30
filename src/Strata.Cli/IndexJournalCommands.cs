using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Indexing;

internal static class IndexJournalCommands
{
    internal const string Help = """
      index journal configure <index> <hours> <root> [--root <root> ...]
      index journal disable <index> --confirm
      index journal list <index>
      index journal status <index>
      index journal prune <index>
    """;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
    };

    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "journal") return false;
        switch (args)
        {
            case ["index", "journal", "configure", var file, var hours, var root, .. var options]:
                if (root.StartsWith("--", StringComparison.Ordinal) ||
                    !long.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var h) ||
                    h <= 0 || h > TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerHour)
                    throw new ArgumentException("Retention must be a positive number of whole hours.");
                var roots = new List<string> { root };
                for (var i = 0; i < options.Length; i += 2)
                {
                    if (options[i] != "--root" || i + 1 >= options.Length ||
                        options[i + 1].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(Help);
                    roots.Add(options[i + 1]);
                }
                PathIndex.ConfigureJournalFile(file, roots, TimeSpan.FromTicks(h * TimeSpan.TicksPerHour));
                Console.WriteLine("Selective journal configured.");
                break;
            case ["index", "journal", "disable", var file, "--confirm"]:
                PathIndex.DisableJournalFile(file);
                Console.WriteLine("Journal disabled and its records removed.");
                break;
            case ["index", "journal", "list", var file]:
                foreach (var entry in PathIndex.ReadJournal(PathIndex.Load(file)))
                    Console.WriteLine(JsonSerializer.Serialize(entry, Json));
                break;
            case ["index", "journal", "status", var file]:
                var index = PathIndex.Load(file);
                Console.WriteLine($"Journal enabled: {index.Journal != null} | Active entries: {PathIndex.ReadJournal(index).Length}");
                if (index.Journal is { } journal)
                {
                    Console.WriteLine($"Retention: {journal.Retention}");
                    foreach (var root in journal.Roots) Console.WriteLine($"Journal root: {root}");
                }
                break;
            case ["index", "journal", "prune", var file]:
                PathIndex.PruneJournalFile(file);
                Console.WriteLine("Expired journal records removed.");
                break;
            default: throw new ArgumentException(Help);
        }
        return true;
    }
}

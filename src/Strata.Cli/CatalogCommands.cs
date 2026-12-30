using CORE.Library;

internal static class CatalogCommands
{
    internal const string Help = """
      catalog init <json>
      catalog add <json> <folder> <relative-exe>
      catalog list <json>
      catalog launch <json> <id>
      catalog relink <json> <id> <new-folder> --confirm
      catalog link <json> <id> <folder> <role>
      catalog unlink <json> <id> <folder>
      catalog target-add|target-remove <json> <id> <relative-exe>
      catalog exclude|include <json> <id> <folder>
      catalog edit <json> <id> [--name <text>] [--category <text>] [--tag <text> ...]
          [--clear-tags] [--favorite on|off|toggle] [--hidden on|off] [--exe <relative-exe>]
    """;

    public static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "catalog") return false;
        switch (args)
        {
            case ["catalog", "init", var path]:
                CatalogStore.Initialize(path);
                Console.WriteLine("Catalog created.");
                break;
            case ["catalog", "add", var path, var folder, var exe]:
                Print(CatalogStore.Add(path, folder, exe));
                break;
            case ["catalog", "list", var path]:
                foreach (var entry in CatalogStore.Read(path)) Print(entry);
                break;
            case ["catalog", "launch", var path, var id]:
                if (!Guid.TryParse(id, out var launchId)) throw new ArgumentException("Invalid catalog ID.");
                using (var process = CatalogStore.Launch(path, launchId))
                    Console.WriteLine($"Started selected copy (PID {process.Id}).");
                break;
            case ["catalog", "relink", var path, var id, var folder, "--confirm"]:
                Print(CatalogStore.Relink(path, ParseId(id), folder, confirmed: true));
                break;
            case ["catalog", "link", var path, var id, var folder, var role]:
                Print(CatalogStore.LinkFolder(path, ParseId(id), folder, role));
                break;
            case ["catalog", "unlink", var path, var id, var folder]:
                Print(CatalogStore.UnlinkFolder(path, ParseId(id), folder));
                break;
            case ["catalog", "target-add", var path, var id, var exe]:
                Print(CatalogStore.AddTarget(path, ParseId(id), exe));
                break;
            case ["catalog", "target-remove", var path, var id, var exe]:
                Print(CatalogStore.RemoveTarget(path, ParseId(id), exe));
                break;
            case ["catalog", "exclude" or "include", var path, var id, var folder]:
                Print(CatalogStore.SetExclusion(path, ParseId(id), folder, args[1] == "exclude"));
                break;
            case ["catalog", "edit", var path, var id, .. var options]:
                if (!Guid.TryParse(id, out var guid)) throw new ArgumentException("Invalid catalog ID.");
                var edit = ParseEdit(options);
                Print(CatalogStore.Edit(path, guid, edit));
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    private static Guid ParseId(string id) => Guid.TryParse(id, out var guid)
        ? guid : throw new ArgumentException("Invalid catalog ID.");

    private static CatalogEdit ParseEdit(string[] options)
    {
        string? name = null, category = null, exe = null;
        bool? favorite = null, hidden = null;
        var toggle = false;
        var tags = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];
            if (option != "--tag" && !seen.Add(option))
                throw new ArgumentException($"Repeated option: {option}");
            string Value()
            {
                if (++i >= options.Length || options[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Missing value for {option}.");
                return options[i];
            }
            switch (option)
            {
                case "--name": name = Value(); break;
                case "--category": category = Value(); break;
                case "--exe": exe = Value(); break;
                case "--tag": tags.Add(Value()); break;
                case "--clear-tags": break;
                case "--favorite":
                    var value = Value();
                    if (value == "toggle") toggle = true;
                    else favorite = ParseBool(value);
                    break;
                case "--hidden": hidden = ParseBool(Value()); break;
                default: throw new ArgumentException($"Unknown option: {option}");
            }
        }
        if (seen.Contains("--clear-tags") && tags.Count > 0)
            throw new ArgumentException("Choose tags or --clear-tags.");
        if (options.Length == 0) throw new ArgumentException("Specify at least one edit.");
        return new(name, category, seen.Contains("--clear-tags") || tags.Count > 0 ? tags.ToArray() : null,
            favorite, toggle, hidden, exe);
    }

    private static bool ParseBool(string value) => value switch
    {
        "on" => true,
        "off" => false,
        _ => throw new ArgumentException("Expected on or off.")
    };

    internal static void Print(CatalogEntry entry)
    {
        Console.WriteLine($"{entry.Id} | {entry.DisplayName ?? entry.DetectedName} | {CatalogStore.Check(entry)}");
        Console.WriteLine($"  Path: {entry.Path}");
        Console.WriteLine($"  Detected name: {entry.DetectedName} | Exe: {entry.Executable}");
        foreach (var target in entry.Targets) Console.WriteLine($"  Alternate executable: {target.Executable}");
        Console.WriteLine($"  Category: {entry.Category ?? "-"} | Tags: {string.Join(", ", entry.Tags)} | Favorite: {entry.Favorite} | Hidden: {entry.Hidden}");
        foreach (var folder in entry.Folders) Console.WriteLine($"  Linked folder: {folder.Path} | {folder.Role}");
        foreach (var folder in entry.Exclusions) Console.WriteLine($"  Excluded folder: {folder}");
    }
}

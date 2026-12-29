using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Modules;

internal static class PluginCommands
{
    internal const string Help = """
      plugins [--pack <json> ...] [--disable <id> ...]
      analyze <folder> [--apps <collection>] [--pack <json> ...] [--disable <id> ...]
      suggest <folder> [--disable <id> ...]
      monitor-sources [--disable <id> ...]
    """;

    public static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("plugins" or "analyze" or "suggest" or "monitor-sources"))
            return false;

        var modules = ModuleRegistry.CreateBundled();
        var positional = new List<string>();
        var packs = new List<string>();
        var disabled = new List<string>();
        string? apps = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--disable":
                    disabled.Add(ReadValue(args, ref i));
                    break;
                case "--pack" when args[0] is "plugins" or "analyze":
                    packs.Add(ReadValue(args, ref i));
                    break;
                case "--apps" when args[0] == "analyze" && apps == null:
                    apps = ReadValue(args, ref i);
                    break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException($"Unknown or repeated option: {args[i]}");
                    positional.Add(args[i]);
                    break;
            }
        }

        if (positional.Count != (args[0] is "analyze" or "suggest" ? 1 : 0))
            throw new ArgumentException($"Usage: {args[0]}\n{Help}");

        // Load every pack before applying flags, so options can appear in any order.
        foreach (var path in packs)
        {
            try
            {
                modules.AddRecognitionPack(File.ReadAllText(path));
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"Pack {path}: {ex.Message}", ex);
            }
        }
        foreach (var id in disabled)
        {
            if (!modules.SetEnabled(id, false))
                throw new ArgumentException($"Unknown module: {id}");
        }

        switch (args[0])
        {
            case "plugins":
                foreach (var module in modules.List())
                    Console.WriteLine($"{module.Id} | {module.Name} | {module.Kind} | API {module.ApiVersion} | {(module.Enabled ? "enabled" : "disabled")} | {module.Description}");
                break;
            case "analyze":
                var library = apps == null ? null : ApplicationDiscovery.Discover(apps);
                var report = FolderInspector.Inspect(positional[0], library, modules);
                Console.WriteLine($"{report.Path} | bundled outcome: {report.Outcome}");
                foreach (var hint in report.Candidates)
                {
                    Console.WriteLine($"{hint.Role} [folder-inspector/{hint.Detector}, {hint.Score:0.##}]");
                    foreach (var reason in hint.Reasons)
                        Console.WriteLine($"  Evidence: {reason}");
                }
                foreach (var hint in report.PackHints)
                {
                    Console.WriteLine($"{hint.Role} [{hint.Source}/{hint.RuleId}] | owner: {hint.Owner ?? "unknown"}");
                    foreach (var evidence in hint.Evidence)
                        Console.WriteLine($"  Evidence: {evidence}");
                }
                foreach (var conflict in report.PackConflicts)
                    Console.WriteLine($"Conflict [{conflict.Source}/{conflict.RuleId}] against {conflict.Against}: {conflict.Reason}");
                foreach (var owner in report.Owners)
                    Console.WriteLine($"Possible owner: {owner.Key} | {owner.Reason} <{owner.Segment}>");
                break;
            case "suggest":
                var suggestions = modules.Suggest(positional[0]);
                if (suggestions.Length == 0)
                    Console.WriteLine("No suggestions.");
                foreach (var suggestion in suggestions)
                    Console.WriteLine($"{suggestion.ModuleId} | {suggestion.Kind} | {suggestion.Path} | {suggestion.Reason}");
                break;
            case "monitor-sources":
                foreach (var source in modules.MonitorSources())
                    Console.WriteLine($"{source.ModuleId} | {source.Kind} | {source.Description}");
                break;
        }
        return true;
    }

    private static string ReadValue(string[] args, ref int index)
    {
        if (++index == args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{args[index - 1]} requires a value.");
        return args[index];
    }
}

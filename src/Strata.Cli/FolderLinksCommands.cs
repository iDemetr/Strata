using System.Text.Json;
using CORE.Library;

internal static class FolderLinksCommands
{
    internal const string Help = """
      links inspect <folder> --apps <root> [--data <root> ...] [--publisher <product> <name> ...] [--corrections <json>]
      links data <product> --apps <root> [--data <root> ...] [--publisher <product> <name> ...] [--corrections <json>]
      links correct <folder> <product> --apps <root> [--apps <root> ...] --corrections <json>
    """;

    public static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "links") return false;
        if (args.Length < 2 || args[1] is not ("inspect" or "data" or "correct"))
            throw new ArgumentException(Help);
        var apps = new List<string>();
        var data = new List<string>();
        var publishers = new List<PublisherAssociation>();
        var positional = new List<string>();
        string? corrections = null;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--apps": apps.Add(Value(args, ref i)); break;
                case "--data": data.Add(Value(args, ref i)); break;
                case "--publisher": publishers.Add(new(Value(args, ref i), Value(args, ref i))); break;
                case "--corrections" when corrections == null: corrections = Value(args, ref i); break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
                    positional.Add(args[i]);
                    break;
            }
        }
        if (args[1] == "correct")
        {
            if (positional.Count != 2 || corrections == null || apps.Count == 0 || data.Count != 0 || publishers.Count != 0)
                throw new ArgumentException(Help);
            FolderLinks.SetCorrection(positional[0], positional[1], corrections, ApplicationDiscovery.Discover(apps));
            Console.WriteLine("Correction saved.");
            return true;
        }
        if (positional.Count != 1 || apps.Count == 0)
            throw new ArgumentException(Help);
        if (args[1] == "inspect" && data.Count == 0) data.Add(positional[0]);
        var discovery = ApplicationDiscovery.Discover(apps);
        object result = args[1] == "inspect"
            ? FolderLinks.Inspect(positional[0], discovery, data, corrections, publishers)
            : FolderLinks.FindData(positional[0], discovery, data, corrections, publishers);
        Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }

    private static string Value(string[] args, ref int index)
    {
        if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException(Help);
        return args[index];
    }
}

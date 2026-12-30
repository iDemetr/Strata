using System.Text;
using CORE.Modules;

internal static class IndexPluginOptions
{
    private const int MaxPackBytes = 1024 * 1024;

    internal static (string[] Args, ModuleRegistry Modules) Prepare(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" ||
            args[1] is not ("cards" or "inventory" or "inventory-report" or "watch"))
            throw new ArgumentException("Expected an indexed command.");
        var modules = ModuleRegistry.CreateBundled();
        var remaining = new List<string> { args[0], args[1] };
        var packs = new List<string>();
        var disabled = new List<string>();
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--pack")
            {
                if (args.Length >= 2 && args[1] == "watch")
                    throw new ArgumentException("--pack is not supported by index watch.");
                packs.Add(ReadValue(args, ref i));
            }
            else if (args[i] == "--disable")
                disabled.Add(ReadValue(args, ref i));
            else
            {
                if (remaining.Count == 2 && (string.IsNullOrWhiteSpace(args[i]) ||
                    args[i].StartsWith("--", StringComparison.Ordinal)))
                    throw new ArgumentException("An index path is required.");
                var option = args[i];
                remaining.Add(option);
                if (option is "--root" or "--catalog" or "--history" or "--sources" or "--observations")
                    remaining.Add(ReadValue(args, ref i));
            }
        }
        if (remaining.Count < 3) throw new ArgumentException("An index path is required.");
        Apply(modules, packs, disabled);
        var required = args[1] switch
        {
            "watch" => new[] { ModuleRegistry.IndexMonitorModuleId },
            "cards" => new[] { ModuleRegistry.IndexedCardsModuleId },
            _ => new[] { ModuleRegistry.InventoryModuleId, ModuleRegistry.IndexedCardsModuleId }
        };
        foreach (var id in required)
            if (modules.Inspect(id)?.Enabled != true)
                throw new InvalidOperationException($"Module is disabled: {id}");
        return (remaining.ToArray(), modules);
    }

    internal static string ReadValue(string[] args, ref int index)
    {
        if (++index == args.Length || string.IsNullOrWhiteSpace(args[index]) ||
            args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{args[index - 1]} requires a value.");
        return args[index];
    }

    internal static void Apply(ModuleRegistry modules, IEnumerable<string> packs, IEnumerable<string> disabled)
    {
        foreach (var path in packs)
        {
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length > MaxPackBytes) throw new InvalidDataException("Pack exceeds the size limit.");
                var bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                if (stream.ReadByte() != -1) throw new IOException("Pack file changed during read.");
                using var buffer = new MemoryStream(bytes);
                using var reader = new StreamReader(buffer, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
                modules.AddRecognitionPack(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException)
            {
                throw new InvalidDataException($"Pack {path}: {ex.Message}", ex);
            }
        }
        foreach (var id in disabled)
            if (!modules.SetEnabled(id, false))
                throw new ArgumentException($"Unknown module: {id}");
    }
}

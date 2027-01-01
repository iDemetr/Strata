using CORE.Indexing;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class ProductDataCommands
{
    internal const string Help = "index data <index> <absolute-path> <evidence-json>";

    internal static bool Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "data") return false;
        if (args is not ["index", "data", var index, var path, var evidencePath])
            throw new ArgumentException(Help);
        var report = ProductData.Query(index, path, ReadEvidence(evidencePath));
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }

    internal static ProductDataEvidence ReadEvidence(string evidencePath)
    {
        // Only the explicitly selected evidence file is read. Indexed paths are never opened.
        using var stream = File.OpenRead(evidencePath);
        const int maxBytes = 1024 * 1024;
        if (stream.Length > maxBytes) throw new ArgumentException("Evidence JSON exceeds the size limit.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new ArgumentException("Evidence JSON changed while reading.");
        ProductDataEvidence evidence;
        try
        {
            evidence = JsonSerializer.Deserialize<ProductDataEvidence>(bytes,
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true, MaxDepth = 16,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
                }) ?? throw new ArgumentException("Expected a product evidence object.");
        }
        catch (JsonException ex) { throw new ArgumentException("Invalid product evidence JSON.", ex); }
        return evidence;
    }
}

using CORE.Indexing;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class UnconventionalCommands
{
    internal const int MaxInputBytes = 8 * 1024 * 1024;

    internal static bool Run(string[] args, Func<string, PathIndexDocument>? load = null,
        Func<string, byte[]>? read = null, TextWriter? output = null)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "corroborate") return false;
        if (args.Length != 4 && !(args.Length == 5 && args[4] == "--registry"))
            throw new ArgumentException("index corroborate <index> <sources-json> [--registry]");
        var bytes = (read ?? ReadBounded)(args[3]);
        if (bytes.Length > MaxInputBytes) throw new ArgumentException("Sources file exceeds the size limit.");
        UnconventionalSource[] sources;
        try
        {
            sources = JsonSerializer.Deserialize<UnconventionalSource[]>(bytes, new JsonSerializerOptions
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                AllowDuplicateProperties = false
            }) ?? throw new ArgumentException("Expected a sources array.");
        }
        catch (JsonException ex) { throw new ArgumentException("Invalid sources JSON.", ex); }
        var index = (load ?? PathIndex.LoadCorroboration)(args[2]);
        var report = UnconventionalEvidence.Evaluate(index, sources, args.Length == 5);
        (output ?? Console.Out).WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }

    private static byte[] ReadBounded(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxInputBytes) throw new ArgumentException("Sources file exceeds the size limit.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException("Sources file changed during read.");
        return bytes;
    }
}

using CORE.Backup;
using System.Text.Json;

internal static class BackupCommands
{
    internal const string Help = """
      backup create <new-zip> <file-or-folder> [<file-or-folder> ...]
      backup inspect <zip>
      backup verify <zip>
      backup restore <zip> <destination> [--apply [--skip-existing]]
      Restore previews by default. Existing files are never overwritten.
    """;

    internal static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "backup") return false;

        switch (args)
        {
            case ["backup", "create", var archive, var first, .. var remaining]:
                if (new[] { archive, first }.Concat(remaining).Any(IsOption))
                    throw new ArgumentException(Help);
                var manifest = Create(archive, new[] { first }.Concat(remaining));
                Console.WriteLine(JsonSerializer.Serialize(manifest, JsonOptions));
                return true;
            case ["backup", "inspect", var archive]:
                if (IsOption(archive)) throw new ArgumentException(Help);
                Console.WriteLine(JsonSerializer.Serialize(BackupArchive.Inspect(archive), JsonOptions));
                return true;
            case ["backup", "verify", var archive]:
                if (IsOption(archive)) throw new ArgumentException(Help);
                Console.WriteLine(JsonSerializer.Serialize(BackupArchive.Verify(archive), JsonOptions));
                Console.WriteLine("Archive verified.");
                return true;
            case ["backup", "restore", var archive, var destination, .. var options]:
                if (IsOption(archive) || IsOption(destination) ||
                    options is not ([] or ["--apply"] or ["--apply", "--skip-existing"]))
                    throw new ArgumentException(Help);
                var preview = BackupArchive.Preview(archive, destination);
                PrintItems(preview);
                if (options.Length == 0)
                {
                    Console.WriteLine("Preview only. Use --apply to restore.");
                    return true;
                }
                var skipExisting = options.Length == 2;
                var restored = BackupArchive.Restore(archive, destination, skipExisting);
                Console.WriteLine($"Restore completed. Result entries: {restored.Count}.");
                return true;
            default:
                throw new ArgumentException(Help);
        }
    }

    private static BackupManifest Create(string archive, IEnumerable<string> sources)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            return BackupArchive.Create(archive, sources, cancellation.Token);
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static bool IsOption(string value) => value.StartsWith("--", StringComparison.Ordinal);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static void PrintItems(IReadOnlyList<RestoreItem> items)
    {
        foreach (var item in items)
            Console.WriteLine($"{(item.Exists ? "Exists" : "New")} | {item.Path}");
    }
}

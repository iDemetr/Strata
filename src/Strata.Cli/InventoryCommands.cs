using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Library;
using CORE.Plugins.Sources;

internal static class InventoryCommands
{
    internal const string Help = "index inventory <db> (--root <program-dir> ... | --all-volumes) [--registry] [--packages] [--catalog <file>] [--history <file>] [--verify-catalog] [--save-observations] [--observations <new-json>] [--summary] [--progress] [--pack <json> ...] [--disable <id> ...] | index inventory-report <db> [observations-json] [--catalog <file>] [--history <file>] [--registry] [--summary] [--pack <json> ...] [--disable <id> ...]";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true
    };
    internal static bool Run(string[] args, ModuleRegistry modules, TextWriter? outputWriter = null,
        CancellationToken cancellationToken = default)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] is not ("inventory" or "inventory-report")) return false;
        if (args[1] == "inventory-report" || cancellationToken.CanBeCanceled)
            return RunCore(args, modules, outputWriter, cancellationToken);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += handler;
        try { return RunCore(args, modules, outputWriter, cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Inventory canceled.");
            Environment.ExitCode = 130;
            return true;
        }
        finally { Console.CancelKeyPress -= handler; }
    }

    private static bool RunCore(string[] args, ModuleRegistry modules, TextWriter? outputWriter, CancellationToken cancellationToken)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] is not ("inventory" or "inventory-report")) return false;
        bool replay = args[1] == "inventory-report";
        if (args.Length < 3) throw new ArgumentException(Help);
        var roots = new List<string>();
        bool all = false, registry = false, packages = false, summary = false, verify = false, progress = false, save = false;
        string? output = null, catalogPath = null, history = null, input = null;
        int firstOption = 3;
        if (replay && args.Length > 3 && !args[3].StartsWith("--", StringComparison.Ordinal)) { input = args[3]; firstOption++; }
        var seen = new HashSet<string>();
        for (int i = firstOption; i < args.Length; i++)
        {
            var option = args[i];
            if (option != "--root" && !seen.Add(option)) throw new ArgumentException(Help);
            switch (option)
            {
                case "--registry": registry = true; break;
                case "--summary": summary = true; break;
                case "--save-observations" when !replay: save = true; break;
                case "--packages" when !replay: packages = true; break;
                case "--progress" when !replay: progress = true; break;
                case "--all-volumes" when !replay: all = true; break;
                case "--verify-catalog" when !replay: verify = true; break;
                case "--catalog":
                case "--history":
                case "--root" when !replay:
                case "--observations" when !replay:
                    if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Help);
                    if (option == "--root") roots.Add(args[i]);
                    else if (option == "--catalog") catalogPath = args[i];
                    else if (option == "--history") history = args[i];
                    else output = args[i];
                    break;
                default: throw new ArgumentException(Help);
            }
        }
        if (!replay && (all == (roots.Count > 0) || verify && catalogPath == null)) throw new ArgumentException(Help);
        if (output != null) output = PathIndex.ValidateObservationDestination(args[2], output);
        var catalog = catalogPath == null ? null : CatalogStore.ReadCatalog(catalogPath);
        var passports = history == null ? null : CollectionHistory.ListPassports(history);
        IndexedCardReport report;
        InventoryObservation observation;
        if (replay)
        {
            (report, observation) = InventorySnapshot.Replay(args[2], modules, input, catalog, passports, registry);
        }
        else
        {
            PathIndexDocument index;
            IndexedIdentityProof[] proofs = [];
            Action<PathIndexProgress>? reportProgress = progress ? p => Console.Error.WriteLine(
                $"Index {p.Phase} | directories={p.Directories} files={p.Files} issues={p.Issues} loaded={p.LoadedEntries} saved={p.SavedEntries} elapsed={p.Elapsed:c}") : null;
            if (verify)
                (index, observation, proofs) = modules.RefreshVerifiedInventory(args[2], all ? null : roots, registry, packages, catalog!, reportProgress, cancellationToken, save);
            else
                (index, observation) = modules.RefreshInventory(args[2], all ? null : roots, registry, packages, reportProgress, cancellationToken, save);
            if (output != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytes = InventorySnapshot.Encode(observation);
                output = PathIndex.ValidateObservationDestination(args[2], output);
                using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(bytes);
            }
            report = modules.BuildIndexedCards(index, observation.Sources, catalog, passports, observation.Packages,
                includeRegistry: registry, identityProofs: proofs);
        }
        (outputWriter ?? Console.Out).WriteLine(JsonSerializer.Serialize(summary
            ? (object)new { report.Statistics, observation.Issues, report.RejectedSources }
            : new { Report = report, observation.Issues }, Json));
        return true;
    }
}

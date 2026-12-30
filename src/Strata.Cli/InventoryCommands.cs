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
    internal const string Help = "index inventory <db> (--root <program-dir> ... | --all-volumes) [--registry] [--packages] [--catalog <file>] [--history <file>] [--verify-catalog] [--observations <new-json>] [--summary] [--progress] | index inventory-report <db> <observations> [--catalog <file>] [--history <file>] [--registry] [--summary]";
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        WriteIndented = true, MaxDepth = 32, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static InventoryObservation Validate(InventoryObservation? o)
    {
        if (o == null || o.IndexUtc == default || o.Sources == null || o.Packages == null || o.Issues == null ||
            o.Sources.Length > UnconventionalEvidence.MaxSources || o.Packages.Length > UnconventionalEvidence.MaxSources ||
            o.Issues.Length > 32768 || o.Sources.Any(s => s == null || !Enum.IsDefined(s.Kind) ||
                string.IsNullOrWhiteSpace(s.SourcePath) || s.SourcePath.Length > 32768 || s.Content == null ||
                s.Content.Length > UnconventionalEvidence.MaxContentChars || s.ObservedUtc != o.IndexUtc) ||
            o.Packages.Any(p => p == null || string.IsNullOrWhiteSpace(p.Identity) || string.IsNullOrWhiteSpace(p.Name) ||
                string.IsNullOrWhiteSpace(p.Source) || p.ObservedUtc != o.IndexUtc || p.Evidence == null ||
                p.Evidence.Any(string.IsNullOrWhiteSpace)) ||
            o.Issues.Any(i => i == null || string.IsNullOrWhiteSpace(i.Source) || string.IsNullOrWhiteSpace(i.Reason)))
            throw new InvalidDataException("Invalid inventory observations.");
        return o;
    }

    private static InventoryObservation Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > MaxBytes) throw new InvalidDataException("Observation file exceeds the limit.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("Observation file changed.");
        try { return Validate(JsonSerializer.Deserialize<InventoryObservation>(bytes, Json)); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid inventory JSON.", ex); }
    }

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
        if (args.Length < (replay ? 4 : 3)) throw new ArgumentException(Help);
        var roots = new List<string>();
        bool all = false, registry = false, packages = false, summary = false, verify = false, progress = false;
        string? output = null, catalogPath = null, history = null;
        var seen = new HashSet<string>();
        for (int i = replay ? 4 : 3; i < args.Length; i++)
        {
            var option = args[i];
            if (option != "--root" && !seen.Add(option)) throw new ArgumentException(Help);
            switch (option)
            {
                case "--registry": registry = true; break;
                case "--summary": summary = true; break;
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
        PathIndexDocument index;
        InventoryObservation observation;
        IndexedIdentityProof[] proofs = [];
        if (replay)
        {
            observation = Read(args[3]);
            index = PathIndex.Load(args[2]);
            if (observation.IndexUtc != index.RefreshedUtc)
                throw new InvalidDataException("Observations do not match this index refresh.");
        }
        else
        {
            Action<PathIndexProgress>? reportProgress = progress ? p => Console.Error.WriteLine(
                $"Index {p.Phase} | directories={p.Directories} files={p.Files} issues={p.Issues} loaded={p.LoadedEntries} saved={p.SavedEntries} elapsed={p.Elapsed:c}") : null;
            if (verify)
                (index, observation, proofs) = modules.RefreshVerifiedInventory(args[2], all ? null : roots, registry, packages, catalog!, reportProgress, cancellationToken);
            else
                (index, observation) = modules.RefreshInventory(args[2], all ? null : roots, registry, packages, reportProgress, cancellationToken);
            if (output != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Validate(observation);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(observation, Json);
                if (bytes.Length > MaxBytes) throw new InvalidDataException("Observation output exceeds the limit.");
                output = PathIndex.ValidateObservationDestination(args[2], output);
                using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(bytes);
            }
        }
        var report = modules.BuildIndexedCards(index, observation.Sources, catalog, passports, observation.Packages,
            includeRegistry: registry, identityProofs: proofs);
        (outputWriter ?? Console.Out).WriteLine(JsonSerializer.Serialize(summary
            ? (object)new { report.Statistics, observation.Issues, report.RejectedSources }
            : new { Report = report, observation.Issues }, Json));
        return true;
    }
}

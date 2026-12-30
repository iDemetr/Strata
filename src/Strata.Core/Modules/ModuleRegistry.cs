using CORE.Library;
using CORE.Logic.Detectors;

namespace CORE.Modules;

public enum ModuleKind { Recognition, Monitoring, Maintenance, Source, Search }

public sealed record ModuleInfo(string Id, string Name, ModuleKind Kind, int ApiVersion,
    bool Enabled, string Description);
public sealed record ModuleSuggestion(string ModuleId, string Kind, string Path, string Reason);
public sealed record ModuleSource(string ModuleId, string Kind, string Description);

// Modules receive observations and return proposals. CORE owns filesystem access and actions.
internal sealed record FolderObservation(string Path, IReadOnlyList<string> Entries)
{
    internal static FolderObservation Read(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory));
        var entries = new DirectoryInfo(path).EnumerateFiles().Select(f => f.Name).ToArray();
        return new(path, Array.AsReadOnly(entries));
    }
}

internal interface IStrataModule
{
    string Id { get; }
    string Name { get; }
    ModuleKind Kind { get; }
    int ApiVersion { get; }
    string Description { get; }
}

internal interface IRecognitionModule : IStrataModule
{
    FolderReport Inspect(FolderObservation observation, AppLibrary? library);
}

internal interface IMaintenanceModule : IStrataModule
{
    ModuleSuggestion[] Suggest(FolderObservation observation);
}

internal interface IMonitoringModule : IStrataModule
{
    ModuleSource[] Sources();
}

internal abstract class StrataModule(string id, string name, ModuleKind kind, string description) : IStrataModule
{
    public string Id => id;
    public string Name => name;
    public ModuleKind Kind => kind;
    public int ApiVersion => ModuleRegistry.CurrentApiVersion;
    public string Description => description;
}

internal sealed class FolderRecognitionModule() : StrataModule(ModuleRegistry.FolderModule,
    "Folder inspector", ModuleKind.Recognition, "Recognizes folder roles from local evidence."), IRecognitionModule
{
    public FolderReport Inspect(FolderObservation observation, AppLibrary? library) =>
        FolderInspector.InspectObserved(observation, library);
}

internal sealed class CacheSuggestionModule() : StrataModule(ModuleRegistry.CacheModule,
    "Cache suggestions", ModuleKind.Maintenance, "Suggests review of likely cache folders without changing files."), IMaintenanceModule
{
    public ModuleSuggestion[] Suggest(FolderObservation observation)
    {
        var name = Path.GetFileName(observation.Path);
        return new[] { "cache", "gpucache", "shadercache", "code cache" }.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? [new(Id, "review-cache", observation.Path, "Folder name suggests a cache. Review before any action.")]
            : [];
    }
}

internal sealed class CollectionHistoryModule() : StrataModule(ModuleRegistry.HistoryModule,
    "Collection history", ModuleKind.Monitoring, "Compares successful collection snapshots."), IMonitoringModule
{
    public ModuleSource[] Sources() => [new(Id, "snapshot", "Successful collection snapshots")];
}

public sealed partial class ModuleRegistry
{
    public const int CurrentApiVersion = 1;
    public const string FolderModule = "folder-inspector";
    public const string CacheModule = "cache-suggestion";
    public const string HistoryModule = "collection-history";
    public const string CandidateSourceModule = "collection-folders";
    public const string SearchModule = "library-text-search";
    public const string ArtifactModule = "collection-artifacts";
    private readonly Dictionary<string, IStrataModule> modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> disabled = new(StringComparer.OrdinalIgnoreCase);

    private ModuleRegistry() { }

    public static ModuleRegistry CreateBundled()
    {
        var registry = new ModuleRegistry();
        registry.Register(new FolderRecognitionModule());
        registry.Register(new CacheSuggestionModule());
        registry.Register(new CollectionHistoryModule());
        registry.Register(new CollectionFolderSource());
        registry.Register(new TextSearchModule());
        registry.Register(new CollectionArtifactSource());
        return registry;
    }

    // Only compiled-in implementations are registered. No assembly loading occurs.
    internal void Register(IStrataModule module)
    {
        if (module.ApiVersion != CurrentApiVersion)
            throw new ArgumentException("Incompatible module API version.");
        if (!modules.TryAdd(module.Id, module))
            throw new ArgumentException("Duplicate module ID.");
    }

    public ModuleInfo[] List() => modules.Values.Select(m => new ModuleInfo(m.Id, m.Name,
        m.Kind, m.ApiVersion, !disabled.Contains(m.Id), m.Description)).ToArray();

    public ModuleInfo? Inspect(string id) =>
        List().FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public bool SetEnabled(string id, bool enabled)
    {
        if (!modules.ContainsKey(id)) return false;
        if (enabled) disabled.Remove(id); else disabled.Add(id);
        return true;
    }

    private IEnumerable<T> Active<T>() where T : IStrataModule =>
        modules.Values.Where(m => !disabled.Contains(m.Id)).OfType<T>();

    internal FolderReport InspectFolder(FolderObservation observation, AppLibrary? library)
    {
        var reports = Active<IRecognitionModule>().Select(m => m.Inspect(observation, library)).ToArray();
        var candidates = reports.SelectMany(r => r.Candidates).OrderByDescending(c => c.Score).ToArray();
        var owners = reports.SelectMany(r => r.Owners).Distinct().ToArray();
        var hints = reports.SelectMany(r => r.PackHints).ToArray();
        var observedReports = reports.Where(r => r.Candidates.Length != 0).ToArray();
        // Pack hints never change the detector's outcome. Independent detector reports
        // require reconciliation before a single match can be claimed.
        var outcome = observedReports.Length switch
        {
            0 => "NoMatch",
            1 => observedReports[0].Outcome,
            _ => "Ambiguous"
        };
        return new(observation.Path, outcome, candidates, owners)
        {
            PackHints = hints,
            AliasHints = reports.SelectMany(r => r.AliasHints).Distinct().ToArray(),
            Associations = library?.BindingsFor(observation.Path) ?? [],
            Installations = library?.InstallationsFor(observation.Path) ?? [],
            PackConflicts = PackEvidence.Conflicts(candidates, owners, hints)
        };
    }
    internal CandidateFolder[] EnumerateCandidates(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues = null)
    {
        var sources = Active<ICandidateSource>().ToArray();
        if (sources.Length == 0) throw new InvalidOperationException("No candidate source is enabled.");
        return sources.SelectMany(source => source.Enumerate(roots, issues))
            .GroupBy(folder => folder.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(folder => folder.Depth).First()).ToArray();
    }
    internal DiscoveredArtifact[] FindArtifacts(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates,
        List<DiscoveryIssue>? issues) =>
        Active<IArtifactSource>().SelectMany(source => source.Scan(roots, candidates, issues))
            .DistinctBy(artifact => artifact.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    internal DiscoveryEntry[] SearchEntries(IReadOnlyList<DiscoveryEntry> entries, string query)
    {
        var search = Active<ISearchModule>().ToArray();
        if (search.Length == 0) throw new InvalidOperationException("No library search module is enabled.");
        return search.SelectMany(module => module.Search(entries, query))
            .DistinctBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public ModuleSource[] MonitorSources() => Active<IMonitoringModule>().SelectMany(m => m.Sources()).ToArray();

    public ModuleSuggestion[] Suggest(string directory)
    {
        var observation = FolderObservation.Read(directory);
        return Active<IMaintenanceModule>().SelectMany(m => m.Suggest(observation)).ToArray();
    }
}

using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;
using CORE.Entities;
using System.Text.Json;

namespace CORE.Modules;

public sealed partial class ModuleRegistry
{
    internal static readonly IBackupModule BuiltInZip = new ZipBackupModule();
    public const int CurrentApiVersion = 1;
    public const string FolderModule = "folder-inspector";
    public const string CacheModule = "cache-suggestion";
    public const string HistoryModule = "collection-history";
    public const string CandidateSourceModule = "collection-folders";
    public const string SearchModule = "library-text-search";
    public const string ArtifactModule = "collection-artifacts";
    public const string DataValueModule = "data-value";
    private readonly Dictionary<string, IStrataModule> modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> disabled = new(StringComparer.OrdinalIgnoreCase);
    internal PluginSettings Settings { get; }
    public StorageRoleSettings StorageRoles => Settings.StorageRoles;

    private ModuleRegistry(PluginSettings settings) => Settings = settings;

    public static ModuleRegistry CreateBundled() => CreateBundled(PluginSettings.Current);

    /// <summary>Creates a registry from a complete UTF-8 settings document without changing global settings.</summary>
    public static ModuleRegistry CreateBundledFromSettings(byte[] utf8Json)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);
        return CreateBundled(PluginSettings.Parse(utf8Json));
    }

    /// <summary>Validates a complete settings document and local additions for this registry only.</summary>
    public static ModuleRegistry CreateBundledFromSettings(byte[] utf8Json, byte[] additions)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);
        ArgumentNullException.ThrowIfNull(additions);
        return CreateBundled(PluginSettings.ParseWithAdditions(utf8Json, additions));
    }

    internal static ModuleRegistry CreateBundled(PluginSettings settings, CORE.Indexing.IVolumeTopologySource? testTopology = null,
        Func<string, string, bool>? testMatches = null)
    {
        var registry = new ModuleRegistry(settings);
        registry.Register(new FolderRecognitionModule(settings));
        registry.Register(new SpecializedDetector("game-progress", "GameProgress"));
        registry.Register(new SpecializedDetector("game-mods", "Mod"));
        registry.Register(new SpecializedDetector("app-plugins", "Plugin"));
        registry.Register(new SpecializedDetector("browser-extensions", "Extension"));
        registry.Register(new CacheSuggestionModule(settings));
        registry.Register(new CollectionHistoryModule());
        registry.Register(new CollectionFolderSource(settings));
        registry.Register(new TextSearchModule());
        registry.Register(new CollectionArtifactSource(settings));
        registry.Register(new IndexMonitorModule());
        registry.Register(new InventoryModule(testTopology == null ? null : () => testTopology, testMatches));
        registry.Register(new IndexedCardsModule());
        registry.RegisterDataValue(new StandardDataValueAssessor());
        registry.Register(BuiltInZip);
        var rules = settings.ApplicationRules;
        if (!rules.IsEmpty)
            registry.AddRecognitionPack(JsonSerializer.Serialize(new
            {
                id = "configured-applications",
                apiVersion = CurrentApiVersion,
                rules
            }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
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

    internal bool IsEnabled(string id) => modules.ContainsKey(id) && !disabled.Contains(id);

    public bool SetEnabled(string id, bool enabled)
    {
        if (!modules.ContainsKey(id)) return false;
        if (enabled) disabled.Remove(id); else disabled.Add(id);
        return true;
    }

    private IEnumerable<T> Active<T>() where T : IStrataModule =>
        modules.Values.Where(m => !disabled.Contains(m.Id)).OfType<T>();

    public void RegisterDataValue(IDataValueAssessor assessor)
    {
        ArgumentNullException.ThrowIfNull(assessor);
        ArgumentException.ThrowIfNullOrWhiteSpace(assessor.Id);
        Register(new DataValueModule(assessor));
    }

    internal IDataValueAssessor[] DataValueAssessors() => Active<DataValueModule>().Cast<IDataValueAssessor>().ToArray();

    public DataValueAssessment[] AssessData(string path, string kind, string[] roles, ObservationState state) =>
        AssessData(DataValueAssessors(), path, kind, roles, state);

    internal static DataValueAssessment[] AssessData(IDataValueAssessor[] assessors, string path, string kind,
        string[] roles, ObservationState state, DataValueContext? context = null)
    {
        var results = assessors.SelectMany(a => context != null && a is IContextualDataValueAssessor contextual
            ? contextual.Assess(path, kind, roles, state, context) : a.Assess(path, kind, roles, state)).ToArray();
        if (results.Length != 0 && state != ObservationState.Fresh)
            return results.Select(r => r with { Recommendation = "Review after refreshing observations" }).ToArray();
        return results.Length != 0 ? results :
            [new("Core", "Unknown", "Unknown", state == ObservationState.Fresh ? "Review manually" :
                "Review after refreshing observations", "No data value assessor supplied evidence.",
                "Value and reproducibility are unknown.")];
    }

    internal IEnumerable<string> RecognitionPackFolders() =>
        Active<PackRecognitionModule>().SelectMany(pack => pack.Folders);

    internal bool IsConfiguredApplicationPack(string id) =>
        !Settings.ApplicationRules.IsEmpty && string.Equals(id, "configured-applications", StringComparison.OrdinalIgnoreCase);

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
            .GroupBy(artifact => artifact.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.GroupBy(artifact => artifact.Kind).OrderBy(kind => kind.Key)
                .Select(kind => new DiscoveredArtifact(group.Key, kind.Key, kind.SelectMany(artifact => artifact.Evidence)
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray())))
            .ToArray();
    internal DiscoveryEntry[] SearchEntries(IReadOnlyList<DiscoveryEntry> entries, string query)
    {
        var search = Active<ISearchModule>().ToArray();
        if (search.Length == 0) throw new InvalidOperationException("No library search module is enabled.");
        return search.SelectMany(module => module.Search(entries, query))
            .DistinctBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public ModuleSource[] MonitorSources() => Active<IMonitoringModule>().SelectMany(m => m.Sources()).ToArray();

    internal Func<string, DiscoveryResult> HistoryDiscovery()
    {
        var history = Require<ICollectionHistoryModule>();
        if (!Active<ICandidateSource>().Any())
            throw new InvalidOperationException("No candidate source is enabled.");
        return root => history.Discover(root, this);
    }

    public ModuleSuggestion[] Suggest(string directory)
    {
        var observation = FolderObservation.Read(directory);
        return Active<IMaintenanceModule>().SelectMany(m => m.Suggest(observation)).ToArray();
    }
}

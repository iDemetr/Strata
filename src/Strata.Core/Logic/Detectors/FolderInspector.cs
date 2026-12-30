using CORE.Library;
using CORE.Modules;
using CORE.Logic.Detectors.Interfaces;
using CORE.Logic.Detectors.Rules;

namespace CORE.Logic.Detectors;

public sealed record FolderHint(string Role, string Detector, double Score, string[] Reasons);
public sealed record OwnerHint(string Name, string Key, string Segment, string Reason);
public sealed record FolderReport(string Path, string Outcome, FolderHint[] Candidates, OwnerHint[] Owners)
{
    public AppLibrary.FolderBinding[] Associations { get; init; } = [];
    public AppLibrary.InstallationBinding[] Installations { get; init; } = [];
    public PackHint[] PackHints { get; init; } = [];
    public PackConflict[] PackConflicts { get; init; } = [];
    public AliasMatch[] AliasHints { get; init; } = [];
}

public static class FolderInspector
{
    // Independent signals of equal weight. One gives a hypothesis, two corroborate it.
    private sealed record Profile(string Id, TypeDetection Type, string Role, RootRegex Name, RequireAnyRegex File);

    private static readonly Profile[] Profiles =
    [
        new("Config", TypeDetection.Config, "Настройки", new(@"^(config(s|uration)?|settings)$"),
            new(@"^(settings|config|preferences|options)\.(json|ini|xml|toml|ya?ml)$")),
        new("Saves", TypeDetection.Data, "Сохранения", new(@"^(saves?|saved games|savegames?)$"),
            new(@"\.(sav|save|ess)$")),
        new("Cache", TypeDetection.Cache, "Кэш", new(@"^(cache|code cache|gpucache|shadercache)$"),
            new(@"\.cache$")),
        new("Logs", TypeDetection.Logs, "Журналы", new(@"^logs?$"), new(@"\.log(\.\d+)?$"))
    ];

    private static readonly DetectionEngine Engine = CreateEngine();

    private static DetectionEngine CreateEngine()
    {
        var engine = new DetectionEngine();
        foreach (var p in Profiles)
            engine.Register(new EntityRules(p.Id, p.Type, 1, p.Name, p.File) { Threshold = 0.5 });
        return engine;
    }

    public static FolderReport Inspect(string directory, AppLibrary? library = null, ModuleRegistry? modules = null)
    {
        var observation = FolderObservation.Read(directory);
        return (modules ?? ModuleRegistry.CreateBundled()).InspectFolder(observation, library);
    }

    internal static FolderReport InspectObserved(FolderObservation observation, AppLibrary? library)
    {
        var path = observation.Path;
        var evidence = new DirectoryEvidence(path, path, observation.Entries);
        var decision = Engine.Explain(evidence, ExecutionPhase.Deep);
        return new(path, decision.Outcome.ToString(), decision.Candidates.Select(Explain).ToArray(),
            library == null ? [] : FindOwners(path, library))
        {
            Associations = library?.BindingsFor(path) ?? [],
            Installations = library?.InstallationsFor(path) ?? [],
            AliasHints = library?.AliasHintsFor(path) ?? []
        };
    }
    // Inspect path components only. Never enumerate parent directories.
    internal static OwnerHint[] FindOwners(string path, AppLibrary library)
    {
        var dir = new DirectoryInfo(path);
        for (int level = 0; level < 3 && dir?.Parent != null; level++, dir = dir.Parent)
        {
            var matches = library.BestMatches(dir.Name)
                .Where(m => m.Strategy is MatchStrategy.Exact or MatchStrategy.Alias)
                .Where(m => m.Value is not Product product || !library.IsExcludedFor(product.Key, path))
                .ToArray();
            if (matches.Length == 0)
                continue;

            return matches.Select(m => new OwnerHint(m.Value.Name,
                m.Value is Product product ? product.Key : m.Value.Name,
                dir.Name,
                (m.Value is Product ? "программа" : "издатель") +
                (m.Strategy == MatchStrategy.Exact ? ", совпало имя" : ", совпал псевдоним")))
                .ToArray();
        }
        return [];
    }

    private static FolderHint Explain(DetectionResult result)
    {
        var p = Profiles.Single(profile => profile.Id == result.DetectorID);
        var evidence = result.Evidence;
        var reasons = new List<string>();
        if (p.Name.Match(evidence.Name, out _))
            reasons.Add($"Имя папки «{evidence.Name}»");
        var file = evidence.Entries.FirstOrDefault(name => p.File.Match(name, out _));
        if (file != null)
            reasons.Add($"Файл «{file}»");
        return new(p.Role, p.Id, result.Score, reasons.ToArray());
    }
}

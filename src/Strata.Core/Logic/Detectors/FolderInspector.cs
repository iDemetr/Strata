using CORE.Library;
using CORE.Modules;
using CORE.Logic.Detectors.Interfaces;
using CORE.Logic.Detectors.Rules;
using CORE.Plugins.Configuration;
using System.Runtime.CompilerServices;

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

    // Settings are immutable. Weak keys let independent configurations share their
    // compiled rules without retaining discarded configurations indefinitely.
    private static readonly ConditionalWeakTable<PluginSettings, CompiledProfiles> Compiled = new();

    private sealed class CompiledProfiles
    {
        public readonly Dictionary<string, Profile> Profiles;
        public readonly DetectionEngine Engine = new();

        public CompiledProfiles(PluginSettings settings)
        {
            Profiles = settings.Profiles.Select(p =>
                new Profile(p.Id, Enum.Parse<TypeDetection>(p.Type), p.Role, new(p.FolderPattern), new(p.FilePattern)))
                .ToDictionary(p => p.Id, StringComparer.Ordinal);
            foreach (var p in Profiles.Values)
                Engine.Register(new EntityRules(p.Id, p.Type, 1, p.Name, p.File) { Threshold = 0.5 });
        }
    }

    public static FolderReport Inspect(string directory, AppLibrary? library = null, ModuleRegistry? modules = null)
    {
        var observation = FolderObservation.Read(directory);
        return (modules ?? ModuleRegistry.CreateBundled()).InspectFolder(observation, library);
    }

    internal static FolderReport InspectObserved(FolderObservation observation, AppLibrary? library) =>
        InspectObserved(observation, library, PluginSettings.Current);

    internal static FolderReport InspectObserved(FolderObservation observation, AppLibrary? library, PluginSettings settings)
    {
        var compiled = Compiled.GetValue(settings, static s => new CompiledProfiles(s));
        var path = observation.Path;
        var evidence = new DirectoryEvidence(path, path, observation.Entries);
        var decision = compiled.Engine.Explain(evidence, ExecutionPhase.Deep);
        return new(path, decision.Outcome.ToString(), decision.Candidates.Select(r => Explain(r, compiled)).ToArray(),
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

    private static FolderHint Explain(DetectionResult result, CompiledProfiles compiled)
    {
        var p = compiled.Profiles[result.DetectorID];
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

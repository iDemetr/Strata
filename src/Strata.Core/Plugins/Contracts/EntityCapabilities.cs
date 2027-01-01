using CORE.Entities;
using CORE.Indexing;
using CORE.Library;

namespace CORE.Modules;

internal sealed record EntityProposalLink(string EntityId, Relation Kind);

internal sealed record EntityProposal(string Key, string TypeId, string Label, string[] Members,
    string Scope, string Reason, params (string Property, string Value)[] Facts)
{
    // Links run from an observed entity to the proposed group. They remain candidate evidence.
    public EntityProposalLink[] Links { get; init; } = [];
    public (string Id, string Role)[] MemberRoles { get; init; } = [];
}

internal interface IEntityDetector : IStrataModule
{
    // Saved locations needed to evaluate this installation, including external data.
    IEnumerable<string> ObservationScopes(string installationId) => [];
    IEnumerable<string> GlobalObservationScopes() => [];
    IEnumerable<EntityProposal> Detect(EntityGraph observations);
}

internal interface IEntityMaintenance : IStrataModule
{
    IEnumerable<ModuleSuggestion> Suggest(ResourceSelection selection);
}

public sealed record EntityMaintenanceReport(ResourceSelection Selection, ModuleSuggestion[] Suggestions);

public sealed partial class ModuleRegistry
{
    internal bool HasEntityDetectors => Active<IEntityDetector>().Any();
    internal IEnumerable<string> GlobalRecognitionScopes(IEnumerable<string> installationIds) =>
        Active<IEntityDetector>().SelectMany(d => d.GlobalObservationScopes().Concat(
            installationIds.SelectMany(id => d.ObservationScopes(id)))).Distinct(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<string> RecognitionScopes(string installationId) =>
        Active<IEntityDetector>().SelectMany(d => d.ObservationScopes(installationId));

    /// <summary>Project a caller-scoped snapshot. Never opens selected locations or catalog executables.</summary>
    public EntityGraph BuildEntities(PathIndexDocument index, UserSelections? selections = null,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null)
    {
        var projection = new EntityProjection(index, selections ?? new([], []), catalog ?? new([], []),
            evidence ?? new([], []), this);
        var observations = projection.Build();
        var detectors = Active<IEntityDetector>().ToArray();
        if (detectors.Length == 0) return observations;
        foreach (var detector in detectors)
            foreach (var proposal in detector.Detect(observations))
                projection.Contribute(detector.Id, proposal, observations);
        return projection.Build();
    }

    public EntityMaintenanceReport ReviewEntities(EntityGraph graph, params string[] ids)
    {
        var selection = graph.Select(ids);
        return new(selection, Active<IEntityMaintenance>().SelectMany(m => m.Suggest(selection)).ToArray());
    }
}

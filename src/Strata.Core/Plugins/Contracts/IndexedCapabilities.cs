using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using CORE.Plugins.Monitoring;
using CORE.Plugins.Sources;

namespace CORE.Modules;

internal interface IIndexMonitorModule : IStrataModule
{
    IndexMonitor Open(string path, bool metadata);
}

internal interface IInventoryModule : IStrataModule
{
    (PathIndexDocument Index, InventoryObservation Observation) Refresh(string database,
        IEnumerable<string>? roots, bool registry, bool packages, Action<PathIndexProgress>? report, CancellationToken cancellationToken, bool saveObservations);
    (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerified(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog, Action<PathIndexProgress>? report, CancellationToken cancellationToken, bool saveObservations);
}

internal interface IIndexedCardsModule : IStrataModule
{
    IndexedCardReport Build(PathIndexDocument index, IReadOnlyList<UnconventionalSource>? sources,
        ProductCatalog? catalog, IReadOnlyList<InstallationPassport>? passports,
        IReadOnlyList<IndexedPackageRecord>? packages, ModuleRegistry modules, bool includeRegistry,
        IReadOnlyList<IndexedIdentityProof>? identityProofs);
}

public sealed partial class ModuleRegistry
{
    public const string IndexMonitorModuleId = "index-monitor";
    public const string InventoryModuleId = "indexed-inventory";
    public const string IndexedCardsModuleId = "indexed-cards";

    private T Require<T>() where T : IStrataModule =>
        Active<T>().SingleOrDefault() ?? throw new InvalidOperationException($"No {typeof(T).Name} capability is enabled.");

    public IndexMonitor OpenIndexMonitor(string path) => OpenIndexMonitor(path, false);

    public IndexMonitor OpenIndexMonitor(string path, bool metadata) => Require<IIndexMonitorModule>().Open(path, metadata);

    public (PathIndexDocument Index, InventoryObservation Observation) RefreshInventory(string database,
        IEnumerable<string>? roots, bool registry = false, bool packages = false, Action<PathIndexProgress>? report = null, CancellationToken cancellationToken = default, bool saveObservations = false) =>
        Require<IInventoryModule>().Refresh(database, roots, registry, packages, report, cancellationToken, saveObservations);

    public (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerifiedInventory(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog, Action<PathIndexProgress>? report = null, CancellationToken cancellationToken = default, bool saveObservations = false) =>
        Require<IInventoryModule>().RefreshVerified(database, roots, registry, packages, catalog, report, cancellationToken, saveObservations);

    /// <summary>Build cards from a saved snapshot without opening indexed targets.</summary>
    public IndexedCardReport BuildStoredCards(string path, IReadOnlyList<UnconventionalSource>? sources = null,
        ProductCatalog? catalog = null, IReadOnlyList<InstallationPassport>? passports = null, bool includeRegistry = false)
    {
        var module = Require<IIndexedCardsModule>();
        // Caller-supplied evidence can reference arbitrary files outside signal folders.
        var index = sources is { Count: > 0 } ? PathIndex.Load(path) : IndexedCards.ReadCardEvidence(path, this);
        return module.Build(index, sources, catalog, passports, null, this, includeRegistry, null);
    }

    public IndexedCardReport BuildIndexedCards(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource>? sources = null, ProductCatalog? catalog = null,
        IReadOnlyList<InstallationPassport>? passports = null, IReadOnlyList<IndexedPackageRecord>? packages = null,
        bool includeRegistry = false, IReadOnlyList<IndexedIdentityProof>? identityProofs = null) =>
        Require<IIndexedCardsModule>().Build(index, sources, catalog, passports, packages, this, includeRegistry, identityProofs);
}

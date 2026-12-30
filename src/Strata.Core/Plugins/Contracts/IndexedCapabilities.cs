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

internal sealed class IndexMonitorModule() : StrataModule(ModuleRegistry.IndexMonitorModuleId,
    "Index monitor", ModuleKind.Monitoring, "Monitors explicitly selected index roots on request."), IIndexMonitorModule, IMonitoringModule
{
    public IndexMonitor Open(string path, bool metadata) => new(path, metadata);
    public ModuleSource[] Sources() => [new(Id, "index-events", "Selected index roots")];
}

internal sealed class InventoryModule(Func<IVolumeTopologySource>? topology = null, Func<string, string, bool>? matches = null) : StrataModule(ModuleRegistry.InventoryModuleId,
    "Indexed inventory", ModuleKind.Source, "Collects selected index and opt-in native inventory observations."), IInventoryModule
{
    public (PathIndexDocument Index, InventoryObservation Observation) Refresh(string database,
        IEnumerable<string>? roots, bool registry, bool packages, Action<PathIndexProgress>? report, CancellationToken cancellationToken, bool saveObservations) =>
        InventorySources.Refresh(database, roots, registry, packages, report, cancellationToken, saveObservations);
    public (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerified(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog, Action<PathIndexProgress>? report, CancellationToken cancellationToken, bool saveObservations) =>
        InventorySources.RefreshVerified(database, roots, registry, packages, catalog, topology, matches, report, cancellationToken, saveObservations);
}

internal sealed class IndexedCardsModule() : StrataModule(ModuleRegistry.IndexedCardsModuleId,
    "Indexed library cards", ModuleKind.Library, "Projects saved index observations into library cards."), IIndexedCardsModule
{
    public IndexedCardReport Build(PathIndexDocument index, IReadOnlyList<UnconventionalSource>? sources,
        ProductCatalog? catalog, IReadOnlyList<InstallationPassport>? passports,
        IReadOnlyList<IndexedPackageRecord>? packages, ModuleRegistry modules, bool includeRegistry,
        IReadOnlyList<IndexedIdentityProof>? identityProofs) =>
        IndexedCards.Build(index, sources, catalog, passports, packages, modules, includeRegistry, identityProofs);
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

    public IndexedCardReport BuildIndexedCards(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource>? sources = null, ProductCatalog? catalog = null,
        IReadOnlyList<InstallationPassport>? passports = null, IReadOnlyList<IndexedPackageRecord>? packages = null,
        bool includeRegistry = false, IReadOnlyList<IndexedIdentityProof>? identityProofs = null) =>
        Require<IIndexedCardsModule>().Build(index, sources, catalog, passports, packages, this, includeRegistry, identityProofs);
}

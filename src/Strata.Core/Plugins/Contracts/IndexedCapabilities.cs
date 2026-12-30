using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using CORE.Plugins.Monitoring;
using CORE.Plugins.Sources;

namespace CORE.Modules;

internal interface IIndexMonitorModule : IStrataModule
{
    IndexMonitor Open(string path);
}

internal interface IInventoryModule : IStrataModule
{
    (PathIndexDocument Index, InventoryObservation Observation) Refresh(string database,
        IEnumerable<string>? roots, bool registry, bool packages);
    (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerified(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog);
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
    public IndexMonitor Open(string path) => new(path);
    public ModuleSource[] Sources() => [new(Id, "index-events", "Selected index roots")];
}

internal sealed class InventoryModule(Func<IVolumeTopologySource>? topology = null, Func<string, string, bool>? matches = null) : StrataModule(ModuleRegistry.InventoryModuleId,
    "Indexed inventory", ModuleKind.Source, "Collects selected index and opt-in native inventory observations."), IInventoryModule
{
    public (PathIndexDocument Index, InventoryObservation Observation) Refresh(string database,
        IEnumerable<string>? roots, bool registry, bool packages) =>
        InventorySources.Refresh(database, roots, registry, packages);
    public (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerified(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog) =>
        InventorySources.RefreshVerified(database, roots, registry, packages, catalog, topology, matches);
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

    public IndexMonitor OpenIndexMonitor(string path) => Require<IIndexMonitorModule>().Open(path);

    public (PathIndexDocument Index, InventoryObservation Observation) RefreshInventory(string database,
        IEnumerable<string>? roots, bool registry = false, bool packages = false) =>
        Require<IInventoryModule>().Refresh(database, roots, registry, packages);

    public (PathIndexDocument Index, InventoryObservation Observation, IndexedIdentityProof[] Proofs) RefreshVerifiedInventory(
        string database, IEnumerable<string>? roots, bool registry, bool packages, ProductCatalog catalog) =>
        Require<IInventoryModule>().RefreshVerified(database, roots, registry, packages, catalog);

    public IndexedCardReport BuildIndexedCards(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource>? sources = null, ProductCatalog? catalog = null,
        IReadOnlyList<InstallationPassport>? passports = null, IReadOnlyList<IndexedPackageRecord>? packages = null,
        bool includeRegistry = false, IReadOnlyList<IndexedIdentityProof>? identityProofs = null) =>
        Require<IIndexedCardsModule>().Build(index, sources, catalog, passports, packages, this, includeRegistry, identityProofs);
}

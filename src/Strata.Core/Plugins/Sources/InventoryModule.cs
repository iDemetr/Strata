using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using CORE.Plugins.Sources;

namespace CORE.Modules;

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

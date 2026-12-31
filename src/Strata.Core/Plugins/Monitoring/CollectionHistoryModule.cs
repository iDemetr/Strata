using CORE.Library;

namespace CORE.Modules;

internal interface ICollectionHistoryModule : IMonitoringModule
{
    DiscoveryResult Discover(string root, ModuleRegistry modules);
}

internal sealed class CollectionHistoryModule() : StrataModule(ModuleRegistry.HistoryModule,
    "Collection history", ModuleKind.Monitoring, "Compares successful collection snapshots."), ICollectionHistoryModule
{
    public ModuleSource[] Sources() => [new(Id, "snapshot", "Successful collection snapshots")];

    // History requires strict discovery. Partial browse results cannot replace a snapshot.
    public DiscoveryResult Discover(string root, ModuleRegistry modules) =>
        ApplicationDiscovery.Discover([root], modules);
}

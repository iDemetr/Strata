using CORE.Modules;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;

namespace CORE.Modules;

internal sealed class CollectionHistoryModule() : StrataModule(ModuleRegistry.HistoryModule,
    "Collection history", ModuleKind.Monitoring, "Compares successful collection snapshots."), IMonitoringModule
{
    public ModuleSource[] Sources() => [new(Id, "snapshot", "Successful collection snapshots")];
}

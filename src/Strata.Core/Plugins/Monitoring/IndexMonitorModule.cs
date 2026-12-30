using CORE.Plugins.Monitoring;

namespace CORE.Modules;

internal sealed class IndexMonitorModule() : StrataModule(ModuleRegistry.IndexMonitorModuleId,
    "Index monitor", ModuleKind.Monitoring, "Monitors explicitly selected index roots on request."), IIndexMonitorModule, IMonitoringModule
{
    public IndexMonitor Open(string path, bool metadata) => new(path, metadata);
    public ModuleSource[] Sources() => [new(Id, "index-events", "Selected index roots")];
}

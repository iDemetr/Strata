using CORE.Modules;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;

namespace CORE.Modules;

internal sealed class CacheSuggestionModule(PluginSettings settings) : StrataModule(ModuleRegistry.CacheModule,
    "Cache suggestions", ModuleKind.Maintenance, "Suggests review of likely cache folders without changing files."), IMaintenanceModule
{
    public ModuleSuggestion[] Suggest(FolderObservation observation)
    {
        var name = Path.GetFileName(observation.Path);
        return settings.Folders.Cache.Contains(name)
            ? [new(Id, "review-cache", observation.Path, "Folder name suggests a cache. Review before any action.")]
            : [];
    }
}

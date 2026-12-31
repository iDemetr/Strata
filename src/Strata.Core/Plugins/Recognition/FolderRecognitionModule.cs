using CORE.Modules;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;

namespace CORE.Modules;

internal sealed class FolderRecognitionModule(PluginSettings settings) : StrataModule(ModuleRegistry.FolderModule,
    "Folder inspector", ModuleKind.Recognition, "Recognizes folder roles from local evidence."), IRecognitionModule
{
    public FolderReport Inspect(FolderObservation observation, AppLibrary? library) =>
        FolderInspector.InspectObserved(observation, library, settings);
}

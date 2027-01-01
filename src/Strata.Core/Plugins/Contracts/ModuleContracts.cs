using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Plugins.Configuration;
using System.Text.Json;

namespace CORE.Modules;

public enum ModuleKind { Recognition, Monitoring, Maintenance, Source, Search, Library, Backup, Assessment }

public sealed record ModuleInfo(string Id, string Name, ModuleKind Kind, int ApiVersion,
    bool Enabled, string Description);
public sealed record ModuleSuggestion(string ModuleId, string Kind, string Path, string Reason);
public sealed record ModuleSource(string ModuleId, string Kind, string Description);

// Modules receive observations and return proposals. CORE owns filesystem access and actions.
internal sealed record FolderObservation(string Path, IReadOnlyList<string> Entries)
{
    internal Func<string, bool>? HasParentFile { get; init; }

    internal static FolderObservation Read(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory));
        var entries = new DirectoryInfo(path).EnumerateFiles().Select(f => f.Name).ToArray();
        return new(path, Array.AsReadOnly(entries));
    }
}

internal interface IStrataModule
{
    string Id { get; }
    string Name { get; }
    ModuleKind Kind { get; }
    int ApiVersion { get; }
    string Description { get; }
}

internal interface IRecognitionModule : IStrataModule
{
    FolderReport Inspect(FolderObservation observation, AppLibrary? library);
}

internal interface IMaintenanceModule : IStrataModule
{
    ModuleSuggestion[] Suggest(FolderObservation observation);
}

internal interface IMonitoringModule : IStrataModule
{
    ModuleSource[] Sources();
}

internal abstract class StrataModule(string id, string name, ModuleKind kind, string description) : IStrataModule
{
    public string Id => id;
    public string Name => name;
    public ModuleKind Kind => kind;
    public int ApiVersion => ModuleRegistry.CurrentApiVersion;
    public string Description => description;
}

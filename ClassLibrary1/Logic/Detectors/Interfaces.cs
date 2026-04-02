
namespace CORE.Logic.Detectors.Interfaces;

internal enum TypeDetection { 
    Repos, Data, UserData, Config,
    Application, Installation, Updaters, Installer, Uninstaller, 
    Binaries, Executers, Cache, Package, SDK, Logs, Salt, Temp, Unknow,
    Version, Branch, Arch
}

internal enum ExecutionPhase
{
    Shallow = 0,
    Deep = 1
}

internal sealed class DirectoryEvidence
{
    public string Path                          { get; init; }
    public string Name                          { get; init; }
    public string Root                          { get; init; }
    public string RelativePath                  { get; init; }

    public IReadOnlyList<string>? Entries       { get; init; }

    public DirectoryEvidence(string path, string root, IEnumerable<string>? entries)
    {
        Name = System.IO.Path.GetFileName(path) ?? "";
        Entries = entries?.ToList() ?? null;

        Path = path;
        Root = root;
        RelativePath = System.IO.Path.GetRelativePath(root, path);
    }
}

internal sealed class RuleContext
{
    public required DirectoryEvidence Evidence  { get; init; }
    public required ExecutionPhase Phase        { get; init; }
}

internal sealed class DetectionResult
{
    public required string DetectorID           { get; init; }
    public required TypeDetection Type          { get; init; }
    public required int Priority                { get; init; }
    public required DirectoryEvidence Evidence  { get; init; }
    public string? Key                          { get; init; } = null;

    /// <summary>Нормализованный score 0..1</summary>
    public required double Score                { get; init; }
}
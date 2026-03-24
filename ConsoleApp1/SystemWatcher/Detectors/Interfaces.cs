using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Interfaces;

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
    public string Path { get; }
    public string Name { get; }
    public string Root { get; }
    public string RelativePath { get; }

    public IReadOnlyList<string> Entries { get; }

    public DirectoryEvidence(string path, string root, IEnumerable<string> entries)
    {
        Name = System.IO.Path.GetFileName(path) ?? "";
        Entries = entries.ToList();

        Path = path;
        Root = root;
        RelativePath = System.IO.Path.GetRelativePath(root, path);
    }
}

internal sealed class RuleContext
{
    public required DirectoryEvidence Evidence { get; init; }
    public required ExecutionPhase Phase { get; init; }
}

internal sealed class DetectionResult
{
    public required string EntityId { get; init; }
    public required TypeDetection Type { get; init; }
    public required int Priority { get; init; }
    public required DirectoryEvidence Evidence { get; init; }

    /// <summary>Нормализованный score 0..1</summary>
    public required double Score { get; init; }
}
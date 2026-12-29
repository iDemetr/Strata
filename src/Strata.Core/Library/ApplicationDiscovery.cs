using CORE.Logic.Detectors;
using CORE.Logic.Detectors.Interfaces;
using CORE.Logic.Detectors.Rules;

namespace CORE.Library;

/// <summary>Finds candidate applications directly below one selected collection folder.</summary>
public static class ApplicationDiscovery
{
    private static readonly EnumerationOptions LocalOnly = new()
    {
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    private static readonly DetectionEngine Engine = CreateEngine();

    private static DetectionEngine CreateEngine()
    {
        // The input contains file names only. A directory named tool.exe is not an executable.
        var executable = new RequireAnyRegex(
            @"^(?!.*(?:setup|unins(?:tall(?:er)?)?|install(?:er)?|updat(?:e|er)|patcher|crashreporter|crashhandler)[._ 0-9-]*(?:x86|x64|arm64)?\.exe$).+\.exe$");
        var gameMarker = new RequireAnyRegex(
            @"^(?:steam_api(?:64)?|UnityPlayer|GameAssembly|EOSSDK-Win(?:32|64)-Shipping)\.dll$",
            @"^.+-Win(?:32|64)-Shipping\.exe$");

        var engine = new DetectionEngine();
        engine.Register(new EntityRules("Game", TypeDetection.Application, 20, executable, gameMarker));
        engine.Register(new EntityRules("Application", TypeDetection.Application, 10, executable));
        return engine;
    }

    public static AppLibrary Discover(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var collection = new DirectoryInfo(Path.GetFullPath(root));
        var library = new AppLibrary();
        var attributes = collection.Attributes;
        if (attributes == (FileAttributes)(-1))
            throw new DirectoryNotFoundException($"Не найдена папка коллекции «{collection.FullName}»");
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Папка коллекции является точкой повторной обработки «{collection.FullName}»");

        foreach (var folder in collection.EnumerateDirectories("*", LocalOnly))
        {
            var files = folder.EnumerateFiles("*", LocalOnly).Select(file => file.Name);
            var evidence = new DirectoryEvidence(folder.FullName, collection.FullName, files);
            var match = Engine.Evaluate(evidence, ExecutionPhase.Shallow);
            if (match == null)
                continue;

            var type = match.DetectorID == "Game" ? TypeEntity.Game : TypeEntity.Application;
            library.Append(folder.FullName, new Product(folder.Name, type, folder.FullName));
        }
        return library;
    }
}

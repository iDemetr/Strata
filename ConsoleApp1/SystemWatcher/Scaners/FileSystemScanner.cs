
using System;
using System.Collections.Generic;
using System.Collections.Specialized;

using ConsoleApp1.SystemWatcher.Entities;
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Detectors.Rules;
using ConsoleApp1.SystemWatcher.Scaners.Factory;

namespace ConsoleApp1.SystemWatcher.Scaners;

internal class Candidate
{
    internal required string AppName { get; set; }
    internal required string RelativePath { get; set; }
    internal required string Root { get; set; }
    internal string Path { get => System.IO.Path.Combine(Root, RelativePath); }
    internal int Score { get; set; }
}

internal class FileSystemScanner
{
    /// <summary>
    /// 
    /// </summary>
    internal Config Config { get; }

    /// <summary>
    /// Фабрика сканеров приложений
    /// </summary>
    internal ScannerFactory AppScannerFactory { get; init; }
    internal DetectionEngine DetectorEngine { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="conf"></param>
    internal FileSystemScanner(Config conf)
    {
        Config = conf;

        AppScannerFactory = new();
        AppScannerFactory.SetScanner(new WindowsAppsScanner());
        AppScannerFactory.SetScanner(new SourceScanner());

        DetectorEngine = new DetectionEngine();
        DetectorEngine.Register(DetectionRules.DetectorWindowsApp);
        DetectorEngine.Register(DetectionRules.DetectorSteamGame);
        DetectorEngine.Register(DetectionRules.DetectorEGSGame);
        DetectorEngine.Register(DetectionRules.DetectorGame);
        DetectorEngine.Register(DetectionRules.DetectorInstallDir);
        DetectorEngine.Register(DetectionRules.DetectorApplication);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<Candidate> ScanSource(out List<string> notDetected)
    {
        notDetected = new List<string>();
        var collection = new List<Candidate>();

        foreach (var dir in Config.GetAppSource())
        {
            collection.AddRange(SearchApps(dir, out var tmp));
            notDetected.AddRange(tmp);
        }

        var gameRepos = Config.GetGamesSource();
        if (gameRepos is null)
            return collection;

        foreach (var dir in gameRepos)
        {
            collection.AddRange(SearchApps(dir, out var tmp));
            notDetected.AddRange(tmp);
        }

        Console.WriteLine("============================================================= Not detected");
        Console.WriteLine(string.Join("\n", notDetected));
        Console.WriteLine("============================================================= Candidates");
        Console.WriteLine(string.Join("\n", collection.Select(x => x.Path)));
        Console.WriteLine("=============================================================");

        return collection;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="root"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<Candidate> SearchApps(string root, out List<string> notDetected)
    {
        return ScanRepo(root, AppScannerFactory, out notDetected);
    }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по правилам детекторов
    /// </summary>
    /// <param name="root">Стартовая директория сканирования</param>
    /// <param name="scanners">Фабрика сканеров - определяет допустимые пути для сканирования</param>
    /// <param name="detectors">Цепочка детекторов - определяет набор правил детекции сущностей</param>
    /// <param name="notDetected">Список просканнированных директорий, для которых не сработал ни один детектор</param>
    /// <returns>Список кандидатов, сгенеренных детекторами</returns>
    internal List<Candidate> ScanRepo(string root, ScannerFactory scanners, out List<string> notDetected)
    {
        var results = new List<Candidate>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notDetectedRecurv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var detections = new List<(DirectoryEvidence, DetectionResult)>();

        bool ScanNode(string path, int depth)
        {
            if (!visited.Add(path))
                return false;

            var isDetectedInSubtree = false;
            var notDetectedSubtree = new List<string>();

            var scanner = scanners.Get(path);
            if (scanner is null)
                return false;

            foreach (var dir in scanner.Scan(path))
            {
                if (!Helpers.TryEnumerateFileSystemEntries(dir, "*", out var entries, SearchOption.TopDirectoryOnly))
                    continue;

                var evidence = new DirectoryEvidence(dir, entries);
                var result = DetectorEngine.Evaluate(evidence, depth <= 2
                        ? ExecutionPhase.Shallow
                        : ExecutionPhase.Deep
                );

                if (result != null)
                {
                    Console.WriteLine(dir+":"+ result.EntityId+" "+ result.Type+" " + result.Score);
                    results.Add(new Candidate()
                    {
                        AppName = Path.GetFileName(dir) ?? "",
                        RelativePath = Path.GetRelativePath(root, dir),
                        Root = root,
                        Score = (int)(result.Score * 100)
                    });

                    detections.Add((evidence, result));
                    isDetectedInSubtree = true;
                }
                else
                {
                    notDetectedSubtree.Add(dir);
                }
            }

            if (depth < Config.MaxScanDepth) foreach (var dir in notDetectedSubtree.ToArray())
            {
                if (ScanNode(dir, depth + 1))
                {
                    isDetectedInSubtree = true;
                    notDetectedSubtree.Remove(dir);
                }
            }

            if (isDetectedInSubtree)
            {
                notDetectedSubtree.ForEach(x => notDetectedRecurv.Add(x));
            }

            return isDetectedInSubtree;
        }

        ScanNode(root, 0);

        //var builder = new EntityGraphBuilder();
        //var graph = builder.Build(detections);

        //// временный debug
        //Console.WriteLine("==================== Applications ====================");
        //foreach (var app in graph.OfKind(EntityKind.Application))
        //{
        //    Console.WriteLine(app.Name);
        //}

        notDetected = notDetectedRecurv.ToList();
        return results;
    }

}

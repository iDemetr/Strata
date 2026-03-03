using System;
using System.Collections.Generic;
using System.Collections.Specialized;

using ConsoleApp1.SystemWatcher.Detectors;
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
    internal DetectorsChain AppDetector { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="conf"></param>
    internal FileSystemScanner(Config conf)
    {
        Config = conf;

        AppScannerFactory = new();
        AppDetector = new();

        AppScannerFactory.SetScanner(new WindowsAppsScanner());
        AppScannerFactory.SetScanner(new SourceScanner());

        AppDetector.SetDetector(new AppDetector(
            new List<DetectionPattern>(){
                Patterns.WinStorePattern
            }, 40, targetRoot: "WindowsApps\\"
        ));
        AppDetector.SetDetector(new AppDetector(
            new List<DetectionPattern>() {
                Patterns.LibSteamPattern,
            }, 50, targetRoot: "steamapps\\common"
        ));
        AppDetector.SetDetector(new AppDetector(
            new List<DetectionPattern>() {
                Patterns.LibEGSPattern,
                Patterns.GamePattern,
                Patterns.DataDirPattern,
                Patterns.UninstallerPattern,
                Patterns.ExecutersPattern,
            }, 50
        ));
        AppDetector.SetDetector(new AppDetector(
            new List<DetectionPattern>() {
                Patterns.InstallDirPattern,
                Patterns.CompiledDirPattern,
                Patterns.BinaryDirPattern,
                Patterns.DataDirPattern,
                Patterns.UninstallerPattern,
                Patterns.UpdaterPattern,
                Patterns.ExecutersPattern,
                //Patterns.PackagePattern
            }, 70
        ));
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
        return ScanRepo(root, AppScannerFactory, AppDetector, out notDetected);
    }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по правилам детекторов
    /// </summary>
    /// <param name="root">Стартовая директория сканирования</param>
    /// <param name="scanners">Фабрика сканеров - определяет допустимые пути для сканирования</param>
    /// <param name="detectors">Цепочка детекторов - определяет набор правил детекции сущностей</param>
    /// <param name="notDetected">Список просканнированных директорий, для которых не сработал ни один детектор</param>
    /// <returns>Список кандидатов, сгенеренных детекторами</returns>
    internal List<Candidate> ScanRepo(string root, ScannerFactory scanners, DetectorsChain detectors, out List<string> notDetected)
    {
        var results = new List<Candidate>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notDetectedRecurv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                var detector = detectors.Get(dir, out int score);
                if (detector != null)
                {
                    results.Add(new Candidate()
                    {
                        AppName = Path.GetFileName(dir) ?? "",
                        RelativePath = Path.GetRelativePath(root, dir),
                        Root = root,
                        Score = score
                    });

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

        notDetected = notDetectedRecurv.ToList();
        return results;
    }

}

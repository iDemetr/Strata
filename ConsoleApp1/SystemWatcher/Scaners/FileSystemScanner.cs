
using System;
using System.Collections.Generic;

using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Scaners.Factory;

namespace ConsoleApp1.SystemWatcher.Scaners;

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

    /// <summary>
    /// Фабрика сканеров
    /// </summary>
    internal ScannerFactory ScannerFactory { get; init; }

    /// <summary>
    /// 
    /// </summary>
    internal DetectionEngine AppDetectorEngine { get; init; }
    /// <summary>
    /// 
    /// </summary>
    internal DetectionEngine DataDetectorEngine { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="conf"></param>
    internal FileSystemScanner(Config conf)
    {
        Config = conf;

        AppScannerFactory = new();
        AppScannerFactory.SetScanner(WindowsAppsScanner.Instance);
        AppScannerFactory.SetScanner(SourceScanner.Instance);

        ScannerFactory = new();
        ScannerFactory.SetScanner(SourceScanner.Instance);

        AppDetectorEngine = new();
        AppDetectorEngine.Register(DetectionRules.DetectorWindowsApp);
        AppDetectorEngine.Register(DetectionRules.DetectorSteamGame);
        AppDetectorEngine.Register(DetectionRules.DetectorEGSGame);
        AppDetectorEngine.Register(DetectionRules.DetectorGame);
        AppDetectorEngine.Register(DetectionRules.DetectorInstallDir);
        AppDetectorEngine.Register(DetectionRules.DetectorSDK);
        AppDetectorEngine.Register(DetectionRules.DetectorInstaller);
        AppDetectorEngine.Register(DetectionRules.DetectorUpdater);
        AppDetectorEngine.Register(DetectionRules.DetectorUninstaller);
        AppDetectorEngine.Register(DetectionRules.DetectorApplication);

        DataDetectorEngine = new();
        DataDetectorEngine.Register(DetectionRules.DetectorUpdater);
        DataDetectorEngine.Register(DetectionRules.DetectorInstaller);
        DataDetectorEngine.Register(DetectionRules.DetectorUninstaller);
        DataDetectorEngine.Register(DetectionRules.DetectorSDK);
        DataDetectorEngine.Register(DetectionRules.DetectorData);
        DataDetectorEngine.Register(DetectionRules.DetectorExecutables);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> ScanSource(IEnumerable<string> repos, out List<string> notDetected)
    {
        notDetected = [];
        var collection = new List<DetectionResult>();

        foreach (var dir in repos)
        {
            collection.AddRange(DetectApps(dir, out var tmp));
            notDetected.AddRange(tmp);
        }

#if DEBUG
        Console.WriteLine("============================================================= Not detected");
        Console.WriteLine(string.Join("\n", notDetected));
        Console.WriteLine("============================================================= Candidates");
        Console.WriteLine(string.Join("\n", collection.Select(x => x.Evidence.Path)));
        Console.WriteLine("=============================================================");
#endif

        return collection;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="root"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> DetectApps(string root, out List<string> notDetected)
    {
        return ScanRepo(root, AppScannerFactory, AppDetectorEngine, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="root"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> DetectData(string root, out List<string> notDetected)
    {
        return ScanRepo(root, ScannerFactory, DataDetectorEngine, out notDetected);
    }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по правилам детекторов
    /// </summary>
    /// <param name="root">Стартовая директория сканирования</param>
    /// <param name="scanners">Фабрика сканеров - определяет допустимые пути для сканирования</param>
    /// <param name="detectionEngine">Цепочка детекторов - определяет набор правил детекции сущностей</param>
    /// <param name="notDetected">Список просканнированных директорий, для которых не сработал ни один детектор</param>
    /// <returns>Список кандидатов, сгенеренных детекторами</returns>
    internal List<DetectionResult> ScanRepo(string root, ScannerFactory scanners, DetectionEngine detectionEngine, 
        out List<string> notDetected)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notDetectedRecurv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var detections = new List<DetectionResult>();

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

                var evidence = new DirectoryEvidence(dir, root, entries);
                var result = detectionEngine.Evaluate(evidence, depth <= 2
                        ? ExecutionPhase.Shallow
                        : ExecutionPhase.Deep
                );

                if (result != null)
                {
                    Console.WriteLine(dir+":"+ result.EntityId+" "+ result.Type+" " + result.Score);
                    detections.Add(result);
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
        return detections;
    }

}

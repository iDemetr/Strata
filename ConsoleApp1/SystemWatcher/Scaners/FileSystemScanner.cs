
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Scaners.Factory;

namespace ConsoleApp1.SystemWatcher.Scaners;

delegate List<DetectionResult> Scanner(string root, out List<DirectoryEvidence> notDetected);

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
    internal ScannerFactory DataScannerFactory { get; init; }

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

        DataScannerFactory = new();
        DataScannerFactory.SetScanner(SourceScanner.Instance);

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
        AppDetectorEngine.Register(DetectionRules.DetectorPortableApp);
        AppDetectorEngine.Register(DetectionRules.DetectorSingleApp);

        DataDetectorEngine = new();
        DataDetectorEngine.Register(DetectionRules.DetectorUpdater);
        DataDetectorEngine.Register(DetectionRules.DetectorInstaller);
        DataDetectorEngine.Register(DetectionRules.DetectorUninstaller);
        DataDetectorEngine.Register(DetectionRules.DetectorSDK);
        DataDetectorEngine.Register(DetectionRules.DetectorConfig);
        DataDetectorEngine.Register(DetectionRules.DetectorJunk);
        DataDetectorEngine.Register(DetectionRules.DetectorData);
        DataDetectorEngine.Register(DetectionRules.DetectorExecutables);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> ScanSource(IEnumerable<string> repos, out List<DirectoryEvidence> notDetected)
    {
        return ScanMachine(repos, DetectApps, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> ScanData(IEnumerable<string> repos, out List<DirectoryEvidence> notDetected)
    {
        return ScanMachine(repos, DetectData, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repos"></param>
    /// <param name="scanner"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    List<DetectionResult> ScanMachine(IEnumerable<string> repos, Scanner scanner, out List<DirectoryEvidence> notDetected)
    {
        notDetected = [];
        var collection = new List<DetectionResult>();

        foreach (var dir in repos)
        {
            collection.AddRange(scanner(dir, out var tmp));
            notDetected.AddRange(tmp);
        }

        return collection;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="root"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> DetectApps(string root, out List<DirectoryEvidence> notDetected)
    {
        return ScanRepo(root, AppScannerFactory, AppDetectorEngine, out notDetected);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="root"></param>
    /// <param name="notDetected"></param>
    /// <returns></returns>
    internal List<DetectionResult> DetectData(string root, out List<DirectoryEvidence> notDetected)
    {
        return ScanRepo(root, DataScannerFactory, DataDetectorEngine, out notDetected);
    }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по правилам детекторов
    /// </summary>
    /// <param name="root">Стартовая директория сканирования</param>
    /// <param name="scanners">Фабрика сканеров - определяет допустимые пути для сканирования</param>
    /// <param name="detectionEngine">Цепочка детекторов - определяет набор правил детекции сущностей</param>
    /// <param name="notDetected">Список просканнированных директорий, для которых не сработал ни один детектор</param>
    /// <returns>Список кандидатов, сгенеренных детекторами</returns>
    List<DetectionResult> ScanRepo(string root, ScannerFactory scanners, DetectionEngine detectionEngine, 
        out List<DirectoryEvidence> notDetected)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notDetectedRecurv = new HashSet<DirectoryEvidence>();
        var detections = new List<DetectionResult>();

        bool ScanNode(string path, int depth)
        {
            if (!visited.Add(path))
                return false;

            var isDetectedInSubtree = false;
            var notDetectedSubtree = new List<DirectoryEvidence>();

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
#if DEBUG
                    Console.WriteLine(dir+":"+ result.EntityId+" "+ result.Type+" " + result.Score);
#endif
                    detections.Add(result);
                    isDetectedInSubtree = true;
                }
                else
                {
                    notDetectedSubtree.Add(evidence);
                }
            }

            if (depth < Config.MaxScanDepth) foreach (var dir in notDetectedSubtree.ToArray())
            {
                if (ScanNode(dir.Path, depth + 1))
                {
                    isDetectedInSubtree = true;
                    notDetectedSubtree.Remove(dir);
                }
            }

            if (isDetectedInSubtree)
            {
                notDetectedRecurv.UnionWith(notDetectedSubtree);
            }

            return isDetectedInSubtree;
        }

        ScanNode(root, 0);

        notDetected = [.. notDetectedRecurv];
        return detections;
    }

}

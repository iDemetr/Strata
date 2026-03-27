
using CORE.Helpers;
using CORE.SystemWatcher.Applications;
using CORE.SystemWatcher.Detectors;
using CORE.SystemWatcher.Interfaces;
using CORE.SystemWatcher.Scaners.Readers;

namespace CORE.SystemWatcher.Scaners.FSScanner;

// --------------------------------------------------------------------------------------------------------------------

internal abstract class ScanStrategyBase : IScanStrategy
{
    public ITraversalStrategy Traversal { get; init; }
    public IScanPolicy Policy { get; init; }

    public ScanStrategyBase() { }
    public ScanStrategyBase(ITraversalStrategy traversal, IScanPolicy policy)
    {
        Traversal = traversal;
        Policy = policy;
    }

    public List<DetectionResult> Scan(string root, out List<DirectoryEvidence> notDetected)
    {
        var session = new ScanSession(root);
        ScanNode(root, root, 0, session);

        notDetected = session.CummulatedResult.NotDetected;
        return session.CummulatedResult.Detections;
    }

    bool ScanNode(string path, string root, int depth, ScanSession session)
    {
        if (session.IsVisited(path))
            return false;

        var matchInSubtree = false;
        var orphans = new List<DirectoryEvidence>();

        foreach (var dir in Traversal.GetChildren(path))
        {
            Policy.TryDetect(dir, root, depth, out var detection, out var evidence);

            if (detection is not null)
            {
                Policy.OnDetected(detection, session.CummulatedResult);
                matchInSubtree = true;
            }
            else if (evidence is not null)
            {
                Policy.OnNotDetected(evidence, depth, session.CummulatedResult);
            }

            if (evidence is not null)
            {
                if (Traversal.ShouldRecurse(evidence, detection, depth) && ScanNode(dir, root, depth + 1, session))
                {
                    matchInSubtree = true;
                }
                else if(detection is null && Traversal.ShouldCollectOrphans)
                {
                    orphans.Add(evidence);
                }
            }
        }

        // orphans попадают в NotDetected только если рядом был хоть один match —
        // они потенциально релевантны для bonding
        if (matchInSubtree && Traversal.ShouldCollectOrphans)
            session.CummulatedResult.NotDetected.AddRange(orphans);

        return matchInSubtree;
    }
}

// --------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Traversal для AppScanner — рекурсивный, собирает orphans 
/// </summary>
internal sealed class RecursiveTraversal : ITraversalStrategy
{
    RepoReaderFactory Factory { get; init; }
    int MaxDepth { get; init; }

    public RecursiveTraversal(RepoReaderFactory factory, int maxDepth)
    {
        Factory = factory;
        MaxDepth = maxDepth;
    }

    public bool ShouldCollectOrphans => true;

    public IEnumerable<string> GetChildren(string path)
    {
        return Factory.Get(path)?.Scan(path) ?? [];
    }

    public bool ShouldRecurse(DirectoryEvidence evidence, DetectionResult detection, int depth)
    {
        return detection is null && depth < MaxDepth;
    }
}

/// <summary>
/// Traversal для DataScanner — плоский, orphans не нужны
/// </summary>
internal sealed class ShallowTraversal : ITraversalStrategy
{
    RepoReaderFactory Factory { get; init; }

    public ShallowTraversal(RepoReaderFactory factory) => Factory = factory;

    public bool ShouldCollectOrphans => false;

    public IEnumerable<string> GetChildren(string path)
    {
        return Factory.Get(path)?.Scan(path) ?? [];
    }
    
    public bool ShouldRecurse(DirectoryEvidence evidence, DetectionResult detection, int depth) => false;
}

// --------------------------------------------------------------------------------------------------------------------

/// <summary>
/// 
/// </summary>
internal sealed class InstallDetectionPolicy : IScanPolicy
{
    DetectionEngine Engine { get; init; }

    public InstallDetectionPolicy(DetectionEngine engine) => Engine = engine;

    public bool TryDetect(string dir, string root, int depth, out DetectionResult? result, out DirectoryEvidence? evidence)
    {
        if (!IOHelpers.TryEnumerateFileSystemEntries(dir, "*", out var entries, SearchOption.TopDirectoryOnly))
        {
            result = null; evidence = null; return false;
        }

        evidence = new DirectoryEvidence(dir, root, entries);
        result = Engine.Evaluate(evidence, depth <= 2
            ? ExecutionPhase.Shallow 
            : ExecutionPhase.Deep);

        return result is not null;
    }

    public void OnDetected(DetectionResult result, ScanResult acc)
    {
#if DEBUG
        //Console.WriteLine($"{result.Evidence.Path}:{result.EntityId} {result.Type} {result.Score}");
#endif
        acc.Detections.Add(result);
    }

    public void OnNotDetected(DirectoryEvidence evidence, int depth, ScanResult acc) { }
}

/// <summary>
/// 
/// </summary>
internal sealed class LibraryBindingPolicy : IScanPolicy
{
    DetectionEngine Engine { get; init; }
    AppLibrary Library { get; init; }

    public LibraryBindingPolicy(DetectionEngine engine, AppLibrary library)
    {
        Engine = engine;
        Library = library;
    }

    public bool TryDetect(string dir, string root, int depth, out DetectionResult? result, out DirectoryEvidence? evidence)
    {
        IOHelpers.TryEnumerateFileSystemEntries(dir, "*", out var entries, SearchOption.TopDirectoryOnly);
        evidence = new DirectoryEvidence(dir, root, entries);

        // Если имя директории известно библиотеке — это уже binding, не detection
        if (Library.TryGetNamespace(evidence.Name, out _) || Library.TryGetApp(evidence.Name, out _))
        {
            result = new DetectionResult()
            {
                EntityId = "LibraryBinding",
                Evidence = evidence,
                Type = TypeDetection.Data,
                Priority = 0,
                Score = 0,
            };

            return true; // пойдёт в OnNotDetected для дальнейшего связывания
        }

        result = null;
        return false;
    }

    public void OnDetected(DetectionResult result, ScanResult acc)
    {
#if DEBUG
        Console.WriteLine($"{result.Evidence.Path}:{result.EntityId} {result.Type} {result.Score}");
#endif
        acc.Detections.Add(result);
    }

    public void OnNotDetected(DirectoryEvidence evidence, int depth, ScanResult acc)
    {
        //=> acc.NotDetected.Add(evidence); // все идут в bonding
    }
}

/// <summary>
/// 
/// </summary>
internal sealed class DeepClassifierPolicy : IScanPolicy
{
    DetectionEngine Engine { get; init; }

    public DeepClassifierPolicy(DetectionEngine engine) => Engine = engine;

    public bool TryDetect(string dir, string root, int depth, out DetectionResult? result, out DirectoryEvidence? evidence)
    {
        IOHelpers.TryEnumerateFileSystemEntries(dir, "*", out var entries, SearchOption.TopDirectoryOnly);

        evidence = new DirectoryEvidence(dir, root, entries);
        result = Engine.Evaluate(evidence, depth <= 2
                ? ExecutionPhase.Shallow
                : ExecutionPhase.Deep
        );

        return result != null;
    }

    public void OnDetected(DetectionResult result, ScanResult acc)
    {
#if DEBUG
        Console.WriteLine($"{result.Evidence.Path}:{result.EntityId} {result.Type} {result.Score}");
#endif
        acc.Detections.Add(result);
    }

    public void OnNotDetected(DirectoryEvidence evidence, int depth, ScanResult acc) { }
}

// --------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Сканер директорий, обнаруживающий топологию установки приложений
/// </summary>
internal class AppScanner : ScanStrategyBase
{
    public AppScanner(RepoReaderFactory sf, DetectionEngine de, short maxScanDepth)
    {
        Traversal = new RecursiveTraversal(sf, maxScanDepth);
        Policy = new InstallDetectionPolicy(de);
    }
}

/// <summary>
/// Быстрый сканнер - возвращает непустые директории, без углубленного анализа содержимого
/// </summary>
internal class DataScanner: ScanStrategyBase
{
    AppLibrary AppLibrary { get; init; }

    public DataScanner(RepoReaderFactory sf, DetectionEngine de, AppLibrary library, short maxScanDepth)
    {
        AppLibrary = library;
        Traversal = new RecursiveTraversal(sf, maxScanDepth);
        Policy = new LibraryBindingPolicy(de, AppLibrary);
    }    
}

/// <summary>
/// Самый мощный сканнер ФС - классифицирует каждый файл и папку в директории
/// </summary>
internal class DataClassifier : ScanStrategyBase
{
    public DataClassifier(RepoReaderFactory sf, DetectionEngine de, short maxScanDepth)
    {
        Traversal = new RecursiveTraversal(sf, maxScanDepth);
        Policy = new DeepClassifierPolicy(de);
    }
}

// --------------------------------------------------------------------------------------------------------------------

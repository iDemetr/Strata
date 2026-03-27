using CORE.SystemWatcher.Interfaces;

namespace CORE.SystemWatcher.Scaners.FSScanner;

// --------------------------------------------------------------------------------------------------------------------

internal interface IScanStrategy
{
    IScanPolicy Policy { get; init; }
    ITraversalStrategy Traversal { get; init; }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по правилам детекторов
    /// </summary>
    /// <param name="root">Стартовая директория сканирования</param>
    /// <param name="notDetected">Список просканнированных директорий, для которых не сработал ни один детектор</param>
    /// <returns>Список кандидатов, сгенеренных детекторами</returns>
    List<DetectionResult> Scan(string root, out List<DirectoryEvidence> notDetected);
}

// --- Политика: что детектировать и как реагировать ---

internal interface IScanPolicy
{
    bool TryDetect(string dir, string root, int depth, out DetectionResult? result, out DirectoryEvidence? evidence);

    void OnDetected(DetectionResult result, ScanResult acc);
    void OnNotDetected(DirectoryEvidence evidence, int depth, ScanResult acc);
}

// --- Обход: как идти по дереву ---

internal interface ITraversalStrategy
{
    // Возвращает дочерние директории узла
    IEnumerable<string> GetChildren(string path);

    // Продолжать ли рекурсию после того, как узел не задетектирован
    bool ShouldRecurse(DirectoryEvidence evidence, DetectionResult detection, int depth);

    // Копить ли orphaned evidence, если в поддереве был хотя бы один match
    bool ShouldCollectOrphans { get; }
}

// --------------------------------------------------------------------------------------------------------------------

sealed class ScanResult
{
    public List<DetectionResult> Detections { get; } = new();
    public List<DirectoryEvidence> NotDetected { get; } = new();
}

// --------------------------------------------------------------------------------------------------------------------

sealed class ScanSession(string root)
{
    internal HashSet<string> Visited { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal string Root { get; init; } = root;
    internal ScanResult CummulatedResult { get; } = new();

    internal bool IsVisited(string path) => !Visited.Add(path);
}

// --------------------------------------------------------------------------------------------------------------------

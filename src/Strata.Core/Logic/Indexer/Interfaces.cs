
using CORE.ConfigsAndPolicy;
using CORE.SystemWatcher;

namespace CORE.Logic.Indexer;

internal class FileEntry
{
    public required string Path { get; init; }
    public long Size { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public FileAttributes Attributes { get; init; }
    public string? Extension { get; init; }
}

/// <summary>
/// Индекс конкретной директории в системе, включая подпапки
/// </summary>
public class Index
{
    /// <summary>
    /// Полный путь
    /// </summary>
    public string Path { get; init; }
    /// <summary>
    /// Оригинальное имя папки
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// Нормализованые имена дочерних элементов
    /// Здесь могут вхождения имен любого уровня вложенности
    /// </summary>
    public HashSet<string> ChildNames { get; init; }

    /// <summary>
    /// Ссылка на родительский индекс
    /// </summary>
    public Index? Parent = null;
    /// <summary>
    /// Ссылки на дочерние индексы директорий - необходимы для древовидной структуры
    /// </summary>
    public List<Index> Childs = new();

    internal Index(string name, string path, HashSet<string> names)
    {
        Path = path;
        Name = name;
        ChildNames = names;
    }
}

/// <summary>
/// Интерфейс индексации системы
/// </summary>
internal abstract class IndexerBase
{
    /// <summary>
    /// Необходим для сбора статистики при индексации
    /// </summary>
    internal SystemStat SystemStat { get; init; }
    /// <summary>
    /// Конфиг работы индексатора, определяет поля:
    /// MaxDepth, IngnoreEntries
    /// </summary>
    internal Config Config { get; init; }

    /// <summary>
    /// Глубина индексации
    /// </summary>
    internal short MaxDepth { get; init; }
    /// <summary>
    /// Игнорируемые сущности для индексации
    /// </summary>
    internal HashSet<string> IngnoreEntries { get; }

    /// <summary>
    /// Словарь всех проиндексированных маршрутов
    /// </summary>
    internal Dictionary<string, Index> Indexes { get; init; } = new();

    internal IndexerBase(SystemStat systemStat, Config config)
    {
        SystemStat = systemStat;
        Config = config;
        IngnoreEntries = config.GetBlackListIndexer();
    }
}


namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal abstract class AScanner(string repo)
{
    /// <summary>
    /// Шаблон пути, который может обработать сканнер
    /// </summary>
    internal string Repo { get; set; } = repo;

    /// <summary>
    /// True - если текущий путь является репозиторием и его надо сканировать вглубь
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract bool Can_Handle(string path);

    /// <summary>
    /// Выполняет обход репозитория
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract IEnumerable<string> Scan(string path);
}

/// <summary>
/// 
/// </summary>
/// <param name="repo"></param>
internal abstract class ADetector()
{
    /// <summary>
    /// Приоритет сканера, для продвижения в выдаче
    /// </summary>
    internal int Priority { get; init; }
    
    /// <summary>
    /// 
    /// </summary>
    internal int ScoreTrashold{ get; init; }

    /// <summary>
    /// 
    /// </summary>
    internal string TargetRoot { get; init; }

    /// <summary>
    /// Набор правил, по которым может работать детектор программ
    /// </summary>
    internal List<DetectionPattern> Patterns { get; init; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract bool Can_Handle(string path);

    /// <summary>
    /// Парсит путь и возрвращает имя приложения
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract string GetAppName(string path);
    /// <summary>
    /// Возвращает домен\вендора приложения
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract string GetDomenName(string path);
    /// <summary>
    /// Возращает версию
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract string GetVersion(string path);
    /// <summary>
    /// Возвращает название ветки, если была обнаружена
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract string GetBranch(string path);
    /// <summary>
    /// Возвращает кандидата - конкретную версию программы, принадлежащую вендору
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract Candidate GetInfo(string path);

    /// <summary>
    /// True - если по текущему пути отработал детектор по паттерну
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal abstract bool IsDetected(string path, out int score);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="patterns"></param>
    /// <returns></returns>
    protected IEnumerable<string> EnumirateMath(string path, List<string>? patterns)
    {
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                return Helpers.GetEntriesByAdvansedPattern(path, pattern);
            }
        }
        return Enumerable.Empty<string>();
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="patterns"></param>
    /// <returns></returns>
    protected int UniqMath(string path, List<string>? patterns)
    {
        var score = 0;
        if (patterns != null)
        {
            foreach (var pattern in patterns)
            {
                if (Helpers.GetEntriesByAdvansedPattern(path, pattern).Any())
                    score++;
            }
        }
        return score;
    }
}

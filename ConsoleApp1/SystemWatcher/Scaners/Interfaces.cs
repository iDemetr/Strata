

namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal abstract class ScannerBase(string repo)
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
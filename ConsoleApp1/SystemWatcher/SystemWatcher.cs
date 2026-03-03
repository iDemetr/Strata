using System;
using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Scaners;

namespace ConsoleApp1.SystemWatcher;

internal class SystemWatcher
{
    /// <summary>
    /// Глобальный? конфиг модуля - где сканировать, как искать, как считать.
    /// Содержит большой набор правил
    /// </summary>
    internal Config Config { get; }

    /// <summary>
    /// 
    /// </summary>
    internal AppLibrary Library { get; } = new();

    /// <summary>
    /// Дополняет индексатор для ведения различной статистики по системе.
    /// </summary>
    internal SystemStat Stats { get; } = new();

    /// <summary>
    /// Индексатор файловой системы
    /// Может индексировать директории приложений или произвольные локации
    /// Хранит глобальный индекс всей системы.
    /// </summary>
    internal AppIndexer Indexer { get; }

    /// <summary>
    /// Необходим для чтения файловой системы
    /// Может сканировать источники, репозитории и различные директории.
    /// </summary>
    internal FileSystemScanner FSScanner { get; }

    /// <summary>
    /// Отвечает за сборку приложения, на основе кандидатов и индексов
    /// </summary>
    internal AppBuilder AppBuilder { get; }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="config"></param>
    internal SystemWatcher(Config config)
    {
        Config = config;
        FSScanner = new(Config);
        Indexer = new(Stats, Config);
        AppBuilder = new(Library,
        [
            Patterns.VersionDetector,
            Patterns.BranchDetector,
            Patterns.UpdaterPattern,
            Patterns.UninstallerPattern,
        ]);
    }

    internal void Refresh()
    {
        var candidates = FSScanner.ScanSource(out var notDetected);
        Indexer.Build(candidates);

        foreach (var (path, dindex) in Indexer.Indexes)
        {
            var raw = new RawAppCandidate()
            {
                Index = dindex,
                Candidate = candidates.Find(x=>x.Path==path)
            };
            var app = AppBuilder.Build(raw);

            Library.Append(app);
            //Console.WriteLine(dindex.Name);
            //Console.WriteLine(string.Join(", ", dindex.ChildNames));
        }

        // TODO: Перед сканированием остальной истемы - нужен индекс обнаруженных приложений
        //FSScanner.ScanData();
    }
}

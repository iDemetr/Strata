using System;

using ConsoleApp1.SystemWatcher.Scaners;

namespace ConsoleApp1.SystemWatcher;

internal class SystemWatcher
{
    internal Config Config { get; }
    internal AppLibrary Library { get; } = new();
    internal SystemStat Stats { get; } = new();
    internal Indexer Indexer { get; }
    internal HeuristicMatcher HeuristicMatcher { get; }
    internal FileSystemScanner FSScanner { get; }
    internal SystemWatcher(Config config)
    {
        Config = config;
        HeuristicMatcher = new();
        FSScanner = new(Config);
        Indexer = new(Stats);
    }

    internal void Refresh()
    {
        var candidates = FSScanner.ScanSource(out var not_indexed);
        Indexer.Build(candidates);

        foreach (var (path, dindex) in Indexer.Indexes)
        {
            Console.WriteLine(dindex.Name);
            Console.WriteLine(string.Join(", ", dindex.ChildNames));
            //foreach (var pathIndex in appIndex.Indexes)
            //{
                //Library.Set(appName, TypeDir.Install, pathIndex.Path);
            //}
            //Library.Get(appName).Index = appIndex;
        }

        // TODO: Перед сканированием остальной истемы - нужен индекс обнаруженных приложений
        //FSScanner.ScanData();
    }
}

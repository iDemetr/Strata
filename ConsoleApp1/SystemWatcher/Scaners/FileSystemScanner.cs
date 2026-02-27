using System;
using System.Collections.Generic;
using System.Collections.Specialized;

using ConsoleApp1.SystemWatcher.Scaners.Factory;

namespace ConsoleApp1.SystemWatcher.Scaners;

internal class Candidate
{
    internal string? Domen { get; set; }
    internal required string AppName { get; set; }
    internal required string Path { get; set; }
    internal string? Version { get; set; }
    internal string? Branch { get; set; }
    internal int Score{ get; set; }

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

    /// <summary>
    /// 
    /// </summary>
    /// <param name="conf"></param>
    internal FileSystemScanner(Config conf)
    {
        Config = conf;
        AppScannerFactory = new();

        AppScannerFactory.SetScanner(new WindowsAppsScanner());
        AppScannerFactory.SetScanner(new SourceScanner());

        DetectorsChain.SetDetector(new PatternDetector(
            new List<DetectionPattern>(){
                Patterns.WinStorePattern
            }, 40, "WindowsApps\\"
        ));
        DetectorsChain.SetDetector(new PatternDetector(
            new List<DetectionPattern>() {
                Patterns.LibSteamPattern,
            }, 50, "steamapps\\common"
        ));
        DetectorsChain.SetDetector(new PatternDetector(
            new List<DetectionPattern>() {
                Patterns.LibEGSPattern,
            }, 50
        ));
        DetectorsChain.SetDetector(new PatternDetector(
            new List<DetectionPattern>() {
                Patterns.GamePattern,
            }, 60
        ));
        DetectorsChain.SetDetector(new AppDetector(
            new List<DetectionPattern>() {
                Patterns.InstallDirPattern,
                Patterns.CompiledDirPattern,
                Patterns.BinaryDirPattern,
                Patterns.DataDirPattern,
                Patterns.UninstallerPattern,
                Patterns.UpdaterPattern,
                Patterns.ExecutersPattern,
                Patterns.PackagePattern
            }, 70
        ));
        //DetectorsChain.SetDetector(new PatternDetector(
        //    new List<DetectionPattern>()
        //    {
        //        //Patterns.BrowserPattern,
        //        //Patterns.GamePattern,
        //    }, 100
        //));
    }

    /// <summary>
    /// 
    /// </summary>
    /// <returns></returns>
    internal List<Candidate> ScanSource(out List<string> not_handled)
    {
        not_handled = new List<string>();
        var collection = new List<Candidate>();

        foreach (var dir in Config.GetAppSource())
        {
            collection.AddRange(SearchApps(dir, out var tmp));
            not_handled.AddRange(tmp);
        }

        var gameRepos = Config.GetGamesSource();
        if (gameRepos is null) 
            return collection;

        foreach (var dir in gameRepos)
        {
            collection.AddRange(SearchApps(dir, out var tmp));
            not_handled.AddRange(tmp);
        }

        return collection;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="dir"></param>
    /// <returns></returns>
    internal List<Candidate> SearchApps(string repo, out List<string> not_handled)
    {
        not_handled = new List<string>();
        var scores = new Dictionary<string, int>();
        var collection = new List<Candidate>();
        var queue = new PriorityQueue<string, int>();
        queue.Enqueue(repo, 0);

        while (queue.TryDequeue(out var path, out var depth))
        {
            var scaner = AppScannerFactory.Get(path);
            foreach (var dir in scaner.Scan(path))
            {
                var detector = DetectorsChain.Get(dir, out int score);
                if (detector is not null)
                {
                    scores.Add(dir, score);
                    var info = detector.GetInfo(dir);
                    info.Score = score;
                    //info.Path = dir;
                    collection.Add(info);
                }
                else if (AppScannerFactory.Get(dir) != null && depth < 3)
                {
                    queue.Enqueue(dir, depth + 1);
                }
                else 
                    not_handled.Add(dir);
            }
        }
        return collection;
    }

    /// <summary>
    /// Выполняет рекурсивный поиск кандидатов по предустановленным детекторам
    /// </summary>
    /// <param name="dir"></param>
    /// <returns></returns>
    internal List<Candidate> ScanRepo(string dir, out List<string> not_handled)
    {
        throw new NotImplementedException();

        //var scaner = ScannerFactory.Get(dir);
        //var collection = new List<Candidate>();
        //not_handled = new List<string>();

        //foreach (var path in scaner.Scan(dir))
        //{
        //    var detector = DetectorsChain.Get(path);
        //    if (detector is not null)
        //    {
        //        var info = detector.GetInfo(path);
        //        //info.Path = path;
        //        collection.Add(info);
        //    }
        //    else
        //    {
        //        not_handled.Add(dir);
        //        Console.WriteLine("Not handled: {0}", path);
        //    }
        //}

        //return collection;
    }
}

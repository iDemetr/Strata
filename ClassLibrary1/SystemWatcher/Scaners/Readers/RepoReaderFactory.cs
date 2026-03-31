
using System.Text.RegularExpressions;

using CORE.Helpers;

namespace CORE.SystemWatcher.Scaners.Readers;

internal class RepoReaderFactory
{
    List<ReaderBase> Scaners { get; } = new();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="scanner"></param>
    internal void SetScanner(ReaderBase scanner)
    {
        Scaners.Add(scanner);
    }

    /// <summary>
    /// Возвращет подходящий парсер репозитория
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal ReaderBase? Get(string path)
    {
        foreach (var scanner in Scaners)
        {
            if (!scanner.Can_Handle(path))
                continue;
            return scanner;
        }
        return null;
    }
}

/// <summary>
/// Легкий сканер репозиториев WindowsStore
/// </summary>
internal class WindowsAppsReader : ReaderBase
{
    public static WindowsAppsReader Instance { get; } = new();

    internal WindowsAppsReader() : base("WindowsApps") { }

    internal override bool Can_Handle(string path)
    {
        //return false;
        // TODO: вынести в конфиги
        var res = Regex.IsMatch(path, $@"\\{Repo}$") ||
            Regex.IsMatch(path, $@"\\ModifiableWindowsApps$") ||
            Regex.IsMatch(path, $@"{Repo}\\Deleted$") ||
            Regex.IsMatch(path, $@"{Repo}\\MovedPackage$") ||
            Regex.IsMatch(path, $@"{Repo}\\Mutable$") ||
            Regex.IsMatch(path, $@"{Repo}\\MutableBackup$");
            //Regex.IsMatch(path, $@"AppData\\Local\\Packages$");

        return res;
    }

    internal override IEnumerable<string> Scan(string path)
    {
        if (IOHelpers.TryEnumerateDirectories(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
        {
            foreach (var dir in childs) yield return dir; 
        }
        yield break;
    }
}

internal class SourceReader : ReaderBase
{
    public static SourceReader Instance { get; } = new();

    string[] Blacklist;

    internal SourceReader() : base("\\")
    {
        // TODO: вынести в конфиги
        Blacklist = ["Common Files", "Microsoft SDK", "WindowsPowerShell", 
            "Microsoft SDKs", "microsoft shared", "Microsoft Shared", 
            "Windows Kits", "WindowsApps", "Reference Assemblies"];
    }

    internal override bool Can_Handle(string path)
    {
        var name = Path.GetFileName(path);
        if (Blacklist.Contains(name))
            return false;

        return path.Contains(Repo);
    }

    internal override IEnumerable<string> Scan(string path)
    {
        if (IOHelpers.TryEnumerateDirectories(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
        {
            foreach (var dir in childs) yield return dir;
        }
        yield break;
    }
}

internal class RepoFileReader : ReaderBase
{
    public static RepoFileReader Instance { get; } = new();

    internal RepoFileReader() : base("\\") { }

    internal override bool Can_Handle(string path) => true;

    internal override IEnumerable<string> Scan(string path)
    {
        if (IOHelpers.TryEnumerateFiles(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
        {
            foreach (var dir in childs) yield return dir;
        }
        yield break;
    }
}

//internal class DefaultReader : ReaderBase
//{
//    internal DefaultReader() : base("\\") { }

//    internal override bool Can_Handle(string path)
//    {
//        var detector = DetectorsChain.Get(path);
//        if (detector is not null)
//            return false;

//        return true;
//    }

//    internal override IEnumerable<string> Scan(string path)
//    {
//        if (Helpers.TryEnumerateDirectories(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
//        {
//            foreach (var dir in childs)
//            {
//                if (Can_Handle(dir))
//                {
//                    foreach (var item in Scan(dir))
//                    {
//                        yield return item;
//                    }
//                }
//                else yield return dir;
//            }
//        }
//        yield break;
//    }
//}


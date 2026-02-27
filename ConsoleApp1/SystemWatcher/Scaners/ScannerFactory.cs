using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal class ScannerFactory
{
    List<AScanner> Scaners { get; } = new();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="scanner"></param>
    internal void SetScanner(AScanner scanner)
    {
        Scaners.Add(scanner);
    }

    /// <summary>
    /// Возвращет подходящий парсер репозитория
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal AScanner? Get(string path)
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
internal class WindowsAppsScanner : AScanner
{
    internal WindowsAppsScanner() : base("WindowsApps") { }

    internal override bool Can_Handle(string path)
    {
        return false;
        var res = Regex.IsMatch(path, $@"\\{Repo}$") ||
            Regex.IsMatch(path, $@"\\ModifiableWindowsApps$") ||
            Regex.IsMatch(path, $@"\\{Repo}\\Deleted$") ||
            Regex.IsMatch(path, $@"\\{Repo}\\MovedPackage$") ||
            Regex.IsMatch(path, $@"\\{Repo}\\Mutable$") ||
            Regex.IsMatch(path, $@"\\{Repo}\\MutableBackup$");

        if (res)
        {
            
        }

        return res;
    }

    internal override IEnumerable<string> Scan(string path)
    {
        if (Helpers.TryEnumerateDirectories(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
        {
            foreach (var dir in childs) yield return dir; 
        }
        yield break;
    }
}

internal class SourceScanner : AScanner
{
    string[] Blacklist = ["Microsoft SDK", "Windows Kits", "WindowsApps", "Reference Assemblies"];
    internal SourceScanner() : base("\\")
    {

    }

    internal override bool Can_Handle(string path)
    {
        var name = Path.GetFileName(path);
        if (Blacklist.Contains(name))
            return false;

        //if (name.Contains("Windows") || name.Contains("Microsoft"))
            //return false;

        return path.Contains(Repo);
    }

    internal override IEnumerable<string> Scan(string path)
    {
        if (Helpers.TryEnumerateDirectories(path, "*", out var childs, opt: SearchOption.TopDirectoryOnly))
        {
            foreach (var dir in childs) yield return dir;
        }
        yield break;
    }
}

//internal class DefaultScanner : AScanner
//{
//    internal DefaultScanner() : base("\\") { }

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


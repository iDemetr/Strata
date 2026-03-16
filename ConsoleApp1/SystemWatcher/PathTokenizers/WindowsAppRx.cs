using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.TopologyAnalyzer;

internal sealed class WindowsAppRx : Regex
{
    //internal WindowsAppRx() : base(@"^(?:(?<Publisher>[^.]+)\.)?(?<Name>[^.]+)(?:\.(?<Channel>[^_]+))?_(?<Version>\d+(?:\.\d+)*)(?:_(?<Architecture>[^_]+)__)?_\S+$", 
    internal WindowsAppRx() : base(@"^(?:(?<Publisher>[^.]+)\.)?(?<Name>.+?)(?:\.(?<Channel>[^_]+))?_(?<Version>\d+(?:\.\d+)*)(?:_(?<Architecture>[^_]+)_)?_\S+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase)
    { }

    internal static string? GetPublisher(Match match) => match.Groups["Publisher"].Success ? match.Groups["Publisher"].Value : null;
    internal static string GetName(Match match) => match.Groups["Name"].Value;
    internal static string? GetChannel(Match match) => match.Groups["Channel"].Success ? match.Groups["Channel"].Value : null;
    internal static string GetVersion(Match match) => match.Groups["Version"].Value;
    internal static string? GetArch(Match match) => match.Groups["Architecture"].Success ? match.Groups["Architecture"].Value : null;
}

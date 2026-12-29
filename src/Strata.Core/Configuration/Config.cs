
using System.Diagnostics.CodeAnalysis;
using CORE.SystemWatcher;

namespace CORE.ConfigsAndPolicy;

/// <summary>
/// 
/// </summary>
public class Config
{
    Dictionary<ESourceType, List<string>> UsersPath { get; } = [];
    public short MaxScanDepth { get; set; } = 2;
    public short MaxDataScanDepth { get; set; } = 1;
    public short MaxAppIndexerDepth { get; set; } = 4;
    public short AppLazyIndexerDepth { get; set; } = 3;

    public Config() {}

    public void SetCustomPath(ESourceType type, string path)
    {
        UsersPath.TryAdd(type, new());
        UsersPath[type].Add(path);
    }

    public IReadOnlyDictionary<ESourceType, List<string>> GetUserPaths()
    {
        return UsersPath;
    }

    public bool TryGetUserPaths(ESourceType type, [NotNullWhen(true)] out IReadOnlyList<string>? paths)
    {
        var res = UsersPath.TryGetValue(type, out var tmp);
        paths = tmp;
        return res;
    }

    public List<string>? GetGamesSource()
    {
        return UsersPath.GetValueOrDefault(ESourceType.GameDir);
    }

    internal HashSet<string> GetBlackListIndexer()
    {
        return new() { "cache", "stats", "dump",
            "localization", "local(?=es)", "translation", "lang",
            "config", "(log)s{0,1}"
        };
    }
}

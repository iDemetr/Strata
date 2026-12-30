
using System.Diagnostics.CodeAnalysis;
using CORE.SystemWatcher;
using CORE.Plugins.Configuration;

namespace CORE.ConfigsAndPolicy;

/// <summary>
/// 
/// </summary>
public class Config
{
    Dictionary<ESourceType, List<string>> UsersPath { get; } = [];
    public short MaxScanDepth { get; set; } = PluginSettings.Current.Scan.MaxScanDepth;
    public short MaxDataScanDepth { get; set; } = PluginSettings.Current.Scan.MaxDataScanDepth;
    public short MaxAppIndexerDepth { get; set; } = PluginSettings.Current.Scan.MaxAppIndexerDepth;
    public short AppLazyIndexerDepth { get; set; } = PluginSettings.Current.Scan.AppLazyIndexerDepth;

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
        return PluginSettings.Current.Scan.IndexerBlacklist.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}

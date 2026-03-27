
namespace CORE;

/// <summary>
/// 
/// </summary>
public enum ESourceType
{
    GameDir, ProgramsDir, ManagersDir, WinAppsDir, AppData
}

/// <summary>
/// 
/// </summary>
public class Config
{
    Dictionary<ESourceType, List<string>> UsersPath { get; } = new();
    public short MaxScanDepth { get; set; } = 2;
    public short MaxDataScanDepth { get; set; } = 1;
    public short MaxAppIndexerDepth { get; set; } = 2;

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

    public bool TryGetUserPaths(ESourceType type, out IReadOnlyList<string>? paths)
    {
        var res = UsersPath.TryGetValue(type, out var tmp);
        paths = tmp;
        return res;
    }


    public List<string>? GetGamesSource()
    {
        return UsersPath.GetValueOrDefault(ESourceType.GameDir, null);
    }
}

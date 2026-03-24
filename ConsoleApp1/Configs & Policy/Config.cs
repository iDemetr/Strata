
namespace ConsoleApp1
{
    enum ESourceType
    {
        GameDir, ProgramsDir, ManagersDir, WinAppsDir, AppData
    }

    internal class Config
    {
        Dictionary<ESourceType, List<string>> UsersPath { get; } = new();
        internal int MaxScanDepth { get; set; } = 2;
        internal short MaxAppIndexerDepth { get; set; } = 2;

        internal Config() {}

        internal void SetCustomPath(ESourceType type, string path)
        {
            UsersPath.TryAdd(type, new());
            UsersPath[type].Add(path);
        }

        internal IReadOnlyDictionary<ESourceType, List<string>> GetUserPaths()
        {
            return UsersPath;
        }

        internal bool TryGetUserPaths(ESourceType type, out IReadOnlyList<string>? paths)
        {
            var res = UsersPath.TryGetValue(type, out var tmp);
            paths = tmp;
            return res;
        }


        internal List<string>? GetGamesSource()
        {
            return UsersPath.GetValueOrDefault(ESourceType.GameDir, null);
        }
    }
}

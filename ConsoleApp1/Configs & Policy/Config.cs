using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleApp1
{
    enum ESourceType
    {
        GameDir, ProgramsDir, ManagersDir, WinAppsDir, AppData
    }

    internal class Config
    {
        internal Dictionary<ESourceType, List<string>> UsersPath { get; } = new();
        internal Dictionary<ESourceType, List<string>> DefaultPath { get; } = new();

        internal SystemVariables Envairment { get; } = new SystemVariables();
        internal int MaxScanDepth { get; set; } = 2;
        internal short MaxAppIndexerDepth { get; set; } = 2;

        internal Config() {

            DefaultPath.Add(ESourceType.ProgramsDir, new()
            {
                Envairment.ProgramFiles,
                Envairment.ProgramFiles86,
                Envairment.CommonFiles,
                Envairment.CommonFiles86
            });
            DefaultPath.Add(ESourceType.WinAppsDir, new()
            {
                Envairment.ProgramFiles+"\\WindowsApps"
            });
            DefaultPath.Add(ESourceType.AppData, new()
            {
                Envairment.AppDataLocal, 
                Envairment.AppDataLocalLow,
                Envairment.AppDataRoaming,
                Envairment.ProgramData
            });
        }

        internal void SetCustomPath(ESourceType type, string path)
        {
            UsersPath.TryAdd(type, new());
            UsersPath[type].Add(path);
        }

        internal List<string> GetAppSource()
        {
            IEnumerable<string> mix = DefaultPath[ESourceType.ProgramsDir];
            //.Union(DefaultPath[ESourceType.WinAppsDir]);
            if (DefaultPath.ContainsKey(ESourceType.ManagersDir))
            {
                mix = mix.Union(DefaultPath[ESourceType.ManagersDir]);
            }
            if (UsersPath.ContainsKey(ESourceType.ProgramsDir))
            {
                mix = mix.Union(UsersPath[ESourceType.ProgramsDir]);
            }
            if (UsersPath.ContainsKey(ESourceType.ManagersDir))
            {
                mix = mix.Union(UsersPath[ESourceType.ManagersDir]);
            }

            return mix.ToList();
        }

        internal List<string>? GetGamesSource()
        {
            return UsersPath.GetValueOrDefault(ESourceType.GameDir, null);
        }

        internal List<string>? GetAppDataDirs()
        {
            return DefaultPath[ESourceType.AppData].
                Union(UsersPath.GetValueOrDefault(ESourceType.AppData)??Enumerable.Empty<string>()).
                ToList();
        }

        internal static Architecture GetArchitecture()
        {
            return Architecture.X64;
        }
    }
}

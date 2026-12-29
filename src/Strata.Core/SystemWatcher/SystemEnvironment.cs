
using System.Collections;
using System.Runtime.InteropServices;

using CORE.ConfigsAndPolicy;

namespace CORE.SystemWatcher;

/// <summary>
/// 
/// </summary>
public enum ESourceType
{
    GameDir, ProgramsDir, ManagersDir, WinAppsDir, AppData
}

/// <summary>
/// Provides access to system environment information, including default application directories, user-specific paths,
/// available drives, and system architecture details.
/// </summary>
/// <remarks>This class centralizes environment-related queries and configuration, allowing consumers to retrieve
/// standard and user-defined locations for applications and data. It also exposes static methods for querying
/// system-wide information such as available drives and processor architecture. Instances are initialized with a
/// configuration object that may influence the returned paths.</remarks>
public sealed class SystemEnvironment
{
    Dictionary<ESourceType, List<string>> DefaultPath { get; } = new();

    SystemVariables Environment { get; } = new SystemVariables();

    Config Config { get; init; }

    public SystemEnvironment(Config config)
    {
        Config = config;

        DefaultPath.Add(ESourceType.ProgramsDir,
            [
                Environment.ProgramFiles,
                Environment.ProgramFiles86,
                Environment.CommonFiles,
                Environment.CommonFiles86
            ]);
        DefaultPath.Add(ESourceType.WinAppsDir,
            [
                Environment.ProgramFiles+"\\WindowsApps"
            ]);
        DefaultPath.Add(ESourceType.AppData,
            [
                Environment.AppDataLocal,
                Environment.AppDataLocalLow,
                Environment.AppDataRoaming,
                Environment.ProgramData
            ]);
    }


    public IReadOnlyList<string> GetAppSource()
    {
        IEnumerable<string> mix = DefaultPath[ESourceType.ProgramsDir];
        //.Union(DefaultPath[ESourceType.WinAppsDir]);
        if (DefaultPath.TryGetValue(ESourceType.ManagersDir, out var managerDirs))
        {
            mix = mix.Union(managerDirs);
        }
        if (Config.TryGetUserPaths(ESourceType.ProgramsDir, out var programsPaths))
        {
            mix = mix.Union(programsPaths);
        }
        if (Config.TryGetUserPaths(ESourceType.ManagersDir, out var managerPaths))
        {
            mix = mix.Union(managerPaths);
        }

        return [.. mix];
    }

    public IReadOnlyList<string> GetAppDataDirs()
    {
        if(Config.TryGetUserPaths(ESourceType.AppData, out var userAppData))
            return [.. DefaultPath[ESourceType.AppData].Union(userAppData)];
        else
            return [.. DefaultPath[ESourceType.AppData]];
    }

    public static IReadOnlySet<string> GetDrivers()
    {
        // Получаем все диски
        var allDrives = DriveInfo.GetDrives();
        var res = new HashSet<string>();

        foreach (DriveInfo drive in allDrives)
        {
            // Проверяем, готов ли диск (вставлен ли CD, подключен ли USB и т.д.)
            // Это важная проверка, чтобы избежать исключения "Device not ready" [citation:2][citation:5]
            if (drive.IsReady)
            {
                Console.WriteLine($"Диск: {drive.Name}");
                Console.WriteLine($"  Тип: {drive.DriveType}");
                Console.WriteLine($"  Метка: {drive.VolumeLabel}");
                Console.WriteLine($"  Файловая система: {drive.DriveFormat}");
                Console.WriteLine($"  Всего места: {drive.TotalSize / (1024 * 1024 * 1024)} GB");
                Console.WriteLine($"  Доступно: {drive.TotalFreeSpace / (1024 * 1024 * 1024)} GB");

                if(drive.DriveType == DriveType.Fixed)
                {
                    res.Add(drive.Name);
                }
            }
            else
            {
                // Для неготовых дисков (например, пустой CD/DVD-привод) можно вывести только имя
                Console.WriteLine($"Диск {drive.Name} (Тип: {drive.DriveType}) - Не готов или не доступен.");
            }
        }

        return res;
    }

    public static Architecture GetArchitecture()
    {
        //// Создаем WMI-запрос к классу Win32_OperatingSystem
        //using (var searcher = new ManagementObjectSearcher("SELECT OSArchitecture FROM Win32_OperatingSystem"))
        //{
        //    foreach (ManagementObject os in searcher.Get())
        //    {
        //        // Возвращаем значение свойства, например, "64-bit" или "32-bit"
        //        return os["OSArchitecture"]?.ToString(); Architecture.
        //    }
        //}
        ////return "Unknown";

        return RuntimeInformation.OSArchitecture;
    }
}


/// <summary>
/// Класс отвечающий за все пути в системе, источником которых является System Variables Paths
/// </summary>
internal sealed class SystemVariables
{
    internal string Home { get; set; }
    internal string AppData { get; set; }
    internal string AppDataLocal { get; set; }
    internal string AppDataLocalLow { get; set; }
    internal string AppDataRoaming { get; set; }
    internal string User { get; set; }
    internal string ProgramData { get; set; }
    internal string ProgramFiles { get; set; }
    internal string ProgramFiles86 { get; set; }
    internal string CommonFiles { get; set; }
    internal string CommonFiles86 { get; set; }
    internal string SystemRoot { get; set; }
    internal string SystemDrive { get; set; }
    internal string TEMP { get; set; }

    internal List<string> PATH { get; } = new();
    internal Dictionary<string, string> VAR { get; } = new();
    internal Dictionary<string, string> Custom_VAR { get; } = new();

    internal string[] ProgramData_sinonims { get; } = [];
    internal string[] Username_sinonims { get; } = [];

    internal SystemVariables()
    {
        var variables = Environment.GetEnvironmentVariables();
        Parse_variables(variables);

        Home                = VAR[SystemNameEnvironment.Home.First()];
        var app_data_path   = VAR[SystemNameEnvironment.AppData.First()];
        User                = VAR[SystemNameEnvironment.User.First()];
        SystemRoot          = VAR[SystemNameEnvironment.SystemRoot.First()];
        SystemDrive         = VAR[SystemNameEnvironment.SystemDrive.First()];
        ProgramData         = VAR[SystemNameEnvironment.ProgramData.First()];
        ProgramFiles        = VAR[SystemNameEnvironment.ProgramFiles.First()];
        ProgramFiles86      = VAR[SystemNameEnvironment.ProgramFiles[1]];
        CommonFiles         = VAR[SystemNameEnvironment.CommonFiles.First()];
        CommonFiles86       = VAR[SystemNameEnvironment.CommonFiles[1]];
        TEMP                = VAR[SystemNameEnvironment.Temp.First()];

        if (app_data_path.Contains("Roaming"))
        {
            AppData = app_data_path.Replace("Roaming", "");
            AppDataRoaming = app_data_path;
        }
        else
        {
            AppData = app_data_path;
            AppDataRoaming = app_data_path + "Roaming";
        }

        AppDataLocal = AppData + "Local";
        AppDataLocalLow = AppData + "LocalLow";

        Check_additional_dublicates();
    }

    /// <summary>
    /// Разбивает переменные окружения на две части - список Path и словарь остальных имён
    /// В учёт идут только переменные, содержающие внутри себя пути.
    /// </summary>
    /// <param name="src"></param>
    void Parse_variables(IDictionary src)
    {
        var all_names = SystemNameEnvironment.get_all();
        foreach (DictionaryEntry entry in src)
        {
            var key = (string)entry.Key;
            var value = (string)(entry.Value ?? "");
            VAR.Add(key, value);

            if (key == "Path")
                PATH.AddRange(value.Split(';'));

            //else if (!VAR.ContainsKey(key))

            if (value.Contains('\\') && all_names.Contains(key)) {
                Custom_VAR.Add(key, value);
            }
        }
    }

    /// <summary>
    /// Пытается найти дополнительные имена переменных окружения, целиком совпадающие в базовыми доменными именами
    /// На случай, если какие-нибудь программы их насоздавали.
    /// </summary>
    void Check_additional_dublicates()
    {
        foreach (var (k, v) in Custom_VAR)
        {
            if (v == Home)
                SystemNameEnvironment.Home.Append(k);

            else if (v == AppData)
                SystemNameEnvironment.AppData.Append(k);

            else if (v == User)
                SystemNameEnvironment.User.Append(k);

            else if (v == SystemRoot)
                SystemNameEnvironment.SystemRoot.Append(k);

            else if (v == SystemDrive)
                SystemNameEnvironment.SystemDrive.Append(k);

            else if (v == ProgramData)
                SystemNameEnvironment.ProgramData.Append(k);

            else if (v == ProgramFiles || v == ProgramFiles86)
                SystemNameEnvironment.ProgramFiles.Append(k);

            else if (v == CommonFiles || v == CommonFiles86)
                SystemNameEnvironment.CommonFiles.Append(k);

            else if (v == TEMP)
                SystemNameEnvironment.Temp.Append(k);
        }
    }
}


namespace CORE.ConfigsAndPolicy;

/// <summary>
/// Дефолтные домены Windows в переменных среды
/// Необходим для обработки переменных по базовым категориям, в случае изменения пользователем.
/// </summary>
struct SystemNameEnvironment
{
    static internal string[] SystemDrive { get; } = ["SystemDrive", "HOMEDRIVE"];
    static internal string[] SystemRoot { get; } = ["windir", "SystemRoot"];
    static internal string[] AppData { get; } = ["APPDATA", "LOCALAPPDATA"];
    static internal string[] User { get; } = ["USERNAME", "USERDOMAIN", "USERDOMAIN_ROAMINGPROFILE"];
    static internal string[] Home { get; } = ["USERPROFILE", "HOMEPATH"];
    static internal string[] ProgramData { get; } = ["ProgramData", "ALLUSERSPROFILE"];
    static internal string[] ProgramFiles { get; } = ["ProgramFiles", "ProgramFiles(x86)", "ProgramW6432"];
    static internal string[] CommonFiles { get; } = ["CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432"];
    static internal string[] Temp { get; } = ["TMP", "TEMP"];

    static internal IEnumerable<string> get_all()
    {
        return SystemDrive.Union(SystemRoot).Union(AppData).Union(User).Union(Home).
            Union(ProgramData).Union(ProgramFiles).Union(CommonFiles).Union(Temp);
    }
}

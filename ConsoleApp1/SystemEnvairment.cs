using System;
using System.Collections;

namespace ConsoleApp1
{
    /// <summary>
    /// Класс отвечающий за все пути в системе, источником которых является System Variables Paths
    /// </summary>
    internal class SystemVariables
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
            parse_variables(variables);

            Home = VAR[SystemNameEnvairment.Home.First()];
            var app_data_path = VAR[SystemNameEnvairment.AppData.First()];
            User = VAR[SystemNameEnvairment.User.First()];
            SystemRoot = VAR[SystemNameEnvairment.SystemRoot.First()];
            SystemDrive = VAR[SystemNameEnvairment.SystemDrive.First()];
            ProgramData = VAR[SystemNameEnvairment.ProgramData.First()];
            ProgramFiles = VAR[SystemNameEnvairment.ProgramFiles.First()];
            ProgramFiles86 = VAR[SystemNameEnvairment.ProgramFiles[1]];
            CommonFiles = VAR[SystemNameEnvairment.CommonFiles.First()];
            CommonFiles86 = VAR[SystemNameEnvairment.CommonFiles[1]];
            TEMP = VAR[SystemNameEnvairment.Temp.First()];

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

            check_additional_dublicates();
        }

        /// <summary>
        /// Разбивает переменные окружения на две части - список Path и словарь остальных имён
        /// В учёт идут только переменные, содержающие внутри себя пути.
        /// </summary>
        /// <param name="src"></param>
        void parse_variables(IDictionary src)
        {
            var all_names = SystemNameEnvairment.get_all();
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
        void check_additional_dublicates()
        {
            foreach (var (k, v) in Custom_VAR)
            {
                if (v == Home)
                    SystemNameEnvairment.Home.Append(k);

                else if (v == AppData)
                    SystemNameEnvairment.AppData.Append(k);

                else if (v == User)
                    SystemNameEnvairment.User.Append(k);

                else if (v == SystemRoot)
                    SystemNameEnvairment.SystemRoot.Append(k);

                else if (v == SystemDrive)
                    SystemNameEnvairment.SystemDrive.Append(k);

                else if (v == ProgramData)
                    SystemNameEnvairment.ProgramData.Append(k);

                else if (v == ProgramFiles || v == ProgramFiles86)
                    SystemNameEnvairment.ProgramFiles.Append(k);

                else if (v == CommonFiles || v == CommonFiles86)
                    SystemNameEnvairment.CommonFiles.Append(k);

                else if (v == TEMP)
                    SystemNameEnvairment.Temp.Append(k);
            }
        }
    }

    /// <summary>
    /// Дефолтные домены Windows в переменных среды
    /// Необходим для обработки переменных по базовым категориям, в случае изменения пользователем.
    /// </summary>
    struct SystemNameEnvairment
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
}

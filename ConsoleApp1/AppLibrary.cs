using System;
using System.Collections.Generic;
using System.Text;

using ConsoleApp1.SystemWatcher;
namespace ConsoleApp1
{
    internal enum TypeDir
    {
        Repos, Install, Data, UserData, Config, Binaries, Cache, Logs, Salt, Temp, Ambiguous, Unknow
    }

    internal class App
    {
        /// <summary>
        /// 
        /// </summary>
        internal string Name { get; private set; }
        
        /// <summary>
        /// 
        /// </summary>
        internal string Company { get; private set; }
        
        /// <summary>
        /// 
        /// </summary>
        internal string Version{ get; private set; }

        /// <summary>
        /// Путь до основной директории приложения
        /// </summary>
        internal string InstallDir { get; private set; }

        /// <summary>
        /// Путь до данных - кешей и логов
        /// </summary>
        internal string DataDir { get; private set; }

        /// <summary>
        /// Возвращет весь занимаемый объем приложения
        /// </summary>
        internal int Size { get { return DataSize.Sum(kvp => kvp.Value); } }

        /// <summary>
        /// Эквивалентные названия приложения
        /// </summary>
        internal List<string> Alliases { get; } = new();

        /// <summary>
        /// Обнаруженные записи в реестре
        /// </summary>
        internal List<string> RegistryRoots { get; } = new();

        /// <summary>
        /// Индекс приложения - все синонимы и домены на основе исполняемых файлов и папок
        /// </summary>
        //internal AppIndex Index { get; set; }

        /// <summary>
        /// Карта занимаемого объема, где ключ - путь, значение - размер байт
        /// </summary>
        internal Dictionary<string, int> DataSize { get; } = new();
        /// <summary>
        /// Все обнаруженные директории одного приложения
        /// </summary>
        internal Dictionary<TypeDir, List<string>> DataLocations { get; } = new();

        internal App(string name)
        {
            this.Name = name;
        }

        internal void SetDir(TypeDir type, string dir)
        {
            if (!DataLocations.ContainsKey(type))
            {
                DataLocations.Add(type, new());
            }

            switch (type)
            {
                case TypeDir.Install:
                    if (InstallDir == null)
                        InstallDir = dir;
                    break;
                case TypeDir.Data:
                    if (DataDir == null)
                        DataDir = dir;
                    break;
            }

            DataLocations[type].Add(dir);
        }

        internal void SetAlliases(string allias)
        {
            Alliases.Add(allias);
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(Name);
            //sb.Append("Alliases:" + string.Join(",", Alliases));
            //sb.AppendLine();
            //sb.AppendLine("Size:" + Size);
            //sb.AppendLine("Data:");
            foreach (var (type, dirs) in DataLocations)
            {
                sb.AppendLine(type+": ");
                dirs?.ForEach(x=> sb.AppendLine("\t- " + x));
            }
            return sb.ToString();
        }
    }

    internal class AppLibrary
    {
        internal Dictionary<string, App> library { get; } = new();

        internal AppLibrary()
        {

        }

        internal App Set(string AppName, TypeDir type, string value)
        {
            App app = Get(AppName) ?? new App(AppName);
            app.SetDir(type, value);
            library.TryAdd(AppName, app);
            return app;
        }

        internal App? Get(string AppName)
        {
            var test = library.FirstOrDefault(app =>
                app.Key == AppName || app.Value.Alliases.Contains(AppName)
            );

            return test.Value ?? null;
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            foreach (var app in library)
            {
                sb.AppendLine(app.Value.ToString());
            }
            return sb.ToString();
        }
    }
}

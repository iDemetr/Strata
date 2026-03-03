using System;
using System.Text;
using System.Collections.Generic;
using Index = ConsoleApp1.SystemWatcher.Indexer.Index;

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
        internal string Name { get; init; }
        
        /// <summary>
        /// Домен \ Компания \ Вендор - некий общий индетификатор для объединения в единое целое
        /// </summary>
        internal string Domen { get; set; }
        
        /// <summary>
        /// Версия приложения, если обнаружена
        /// </summary>
        internal string? Version { get; set; }
        
        /// <summary>
        /// Версия сборки, если обнаружена
        /// </summary>
        internal string? Branch { get; set; }

        /// <summary>
        /// Путь до основной директории приложения
        /// </summary>
        internal string InstallDir { get; private set; }

        /// <summary>
        /// Главный путь до данных - кешей и логов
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
        internal Index Fingerprint { get; set; }

        /// <summary>
        /// Связанные модули приложения - обновляторы, и прочее
        /// </summary>
        internal Dictionary<string, AppModule> Modules { get; } = new();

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
            sb.AppendLine("V:" + Version);
            sb.AppendLine("Domen:" + Domen);
            sb.AppendLine("Branch:" + Branch);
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

    internal class AppModule
    {
        /// <summary>
        /// Название модуля приложения
        /// </summary>
        internal string Name { get; private set; }

        /// <summary>
        /// Название основного приложения
        /// </summary>
        internal string Parent { get; private set; }

        /// <summary>
        /// Версия модуля
        /// </summary>
        internal string? Version { get; private set; }

        /// <summary>
        /// 
        /// </summary>
        internal string? Branch { get; init; }

        /// <summary>
        /// Путь до основной директории модуля
        /// </summary>
        internal string InstallDir { get; private set; }

        /// <summary>
        /// Легкий индекс модуля
        /// </summary>
        internal Index Index { get; private set; }
    }

    internal class AppLibrary
    {
        internal Dictionary<string, App> library { get; } = new();

        internal AppLibrary() { }

        internal void Append(App app)
        {
            library.TryAdd(app.Name, app);
        }

        internal App Set(string appName, TypeDir type, string value)
        {
            App app = Get(appName) ?? new App(appName);
            app.SetDir(type, value);
            library.TryAdd(appName, app);
            return app;
        }

        internal App? Get(string appName)
        {
            var test = library.FirstOrDefault(app =>
                app.Key == appName || app.Value.Alliases.Contains(appName)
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

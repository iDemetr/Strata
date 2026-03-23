using System;
using System.Collections.Generic;
using System.Text;

namespace ConsoleApp1.SystemWatcher
{
    internal class SourceAggregation
    {
        readonly Config Config;
        static List<string> StatePath;

        internal SourceAggregation(Config config)
        {
            Config = config;
        }

        internal IReadOnlyList<string> GetSources()
        {
            var apps = Config.GetAppSource();
            var games = Config.GetGamesSource();
            if (games is not null)
                StatePath = [.. apps.Union(games)];
            else
                StatePath = apps;

            return StatePath;
        }

        internal static string GetRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            foreach (string basePath in StatePath)
            {
                if (string.IsNullOrEmpty(basePath))
                    continue;

                try
                {
                    // Path.GetRelativePath сам обработает регистр и разделители
                    string relativePath = Path.GetRelativePath(basePath, path);

                    // Если путь не начинается с "..", значит он действительно относительно basePath
                    if (!relativePath.StartsWith("..", StringComparison.Ordinal))
                    {
                        return relativePath;
                    }
                }
                catch
                {
                    // Продолжаем проверять другие базовые пути
                    continue;
                }
            }

            return path;
        }
    }
}

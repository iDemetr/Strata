using System;
using System.Collections.Generic;
using System.Text;

namespace ConsoleApp1.SystemWatcher
{
    internal class SourceAggregation
    {
        readonly Config Config;

        internal SourceAggregation(Config config)
        {
            Config = config;
        }

        internal IReadOnlyList<string> GetSources()
        {
            var apps = Config.GetAppSource();
            var games = Config.GetGamesSource();
            if (games is not null)
                return [..apps.Union(games)];

            return apps;
        }
    }
}

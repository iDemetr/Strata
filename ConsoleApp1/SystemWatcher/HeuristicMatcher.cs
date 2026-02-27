using System;
using System.Text;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher;

internal class HeuristicMatcher
{
    internal Indexer Indexer { get; set; }
    internal Regex PatternInstallDir { get; init; }

    internal HeuristicMatcher() {
        PatternInstallDir = Helpers.BuildAnyPatternRegex(["bin", "uninstall", "exe", "bat", "ps1"]);
    }


    internal bool IsRepo(string path)
    {
        var appIndex = Indexer.BuildLazyIndex(path, maxDepth: 1);
        return appIndex.ChildNames.Any();
    }

    internal bool IsInstallDir(string path)
    {
        var appIndex = Indexer.BuildLazyIndex(path, maxDepth: 1);
        return appIndex.ChildNames.Any(x => {
            x = x.Normalize();
            return PatternInstallDir.IsMatch(x);
        });
    }


}

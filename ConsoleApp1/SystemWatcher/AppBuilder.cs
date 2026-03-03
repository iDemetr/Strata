using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Scaners;

using Index = ConsoleApp1.SystemWatcher.Indexer.Index;

namespace ConsoleApp1.SystemWatcher;

internal class RawAppCandidate
{
    internal required Candidate Candidate { get; init; }
    internal required Index Index { get; init; }
}

internal class AppBuilder
{
    List<DetectionPattern> Patterns;
    AppLibrary AppLibrary { get; init; }

    internal AppBuilder(AppLibrary library, List<DetectionPattern> patterns)
    {
        Patterns = patterns;
        AppLibrary = library;
    }

    internal App Build(RawAppCandidate raw)
    {
        var name = "";
        var version = "";
        var vendor = "";
        var branch = "";

        IEnumerable<string> pathItems = raw.Candidate.RelativePath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        if (pathItems.Count() > 1)
        {
            foreach ((var type, var pattern, var item) in MathPatterns(pathItems))
            {
                if (type == TypeDetection.Version)
                {
                    var match = Regex.Match(item, pattern, RegexOptions.IgnoreCase);
                    version = match.Value;
                    var namePart = item.Replace(version, "").TrimEnd('-', '_', '.', ' ');

                    pathItems = pathItems.Where(x => x != item);
                    if (!string.IsNullOrEmpty(namePart))
                        pathItems = pathItems.Append(namePart);
                }
                if (type == TypeDetection.Branch)
                {
                    branch = pattern ?? "";
                    pathItems = pathItems.Where(x => x != item);
                }
            }

            if (pathItems.Count() > 1)
                vendor = pathItems.First();
        }
        name = pathItems.Last();

        var app = AppLibrary.Get(name) ?? new App(name);
        app.Fingerprint = raw.Index;
        app.Version = version;
        app.Domen = vendor;
        app.Branch = branch;

        app.SetDir(TypeDir.Install, raw.Index.Path);

        return app;
    }

    IEnumerable<(TypeDetection, string, string)> MathPatterns(IEnumerable<string> dir)
    {
        foreach (var item in dir)
        {
            foreach (var pattern in Patterns)
            {
                var math = pattern.AnyRequiredItems?.Find(x => Regex.IsMatch(item, x, RegexOptions.IgnoreCase));
                if (math is not null)
                    yield return (pattern.Type, math, item);
            }
        }
    }
}

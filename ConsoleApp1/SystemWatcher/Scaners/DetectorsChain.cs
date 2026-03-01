using System;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal class DetectorsChain
{
    List<ADetector> Detectors { get; } = new List<ADetector>();

    Dictionary<string, ADetector> CacheDectors { get; } = new();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="scanner"></param>
    internal void SetDetector(ADetector scanner)
    {
        Detectors.Add(scanner);
        // Сортируем по приоритету
        //Scanners.Sort(x => x.Priority);
    }

    /// <summary>
    /// Возвращет подходящий парсер репозитория
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal ADetector? Get(string path, out int score)
    {
        score = 0;

        if (CacheDectors.ContainsKey(path))
            return CacheDectors[path];

        foreach (var detector in Detectors)
        {
            if (!detector.Can_Handle(path))
                continue;

            var is_handled = detector.IsDetected(path, out score);
            if (is_handled)
            {
                CacheDectors.Add(path, detector);
                return detector;
            }
        }
        return null;
    }
}

internal class PatternDetector : ADetector
{
    internal PatternDetector(List<DetectionPattern> patterns, int priority, int scoreTrashold = 100, string? targetRoot = null) 
        : base(priority, scoreTrashold, targetRoot ?? "\\")
    {
        Patterns = patterns;
    }

    internal override bool Can_Handle(string path)
    {
        // TODO: временно, нужно проверять наперед (что внутри пути) а не сам путь?
        // Возможно, стоит пройтись по шаблонам.
        return path.Contains(TargetRoot);
    }

    internal override bool IsDetected(string path, out int score)
    {
        score = 0;
        var name = Path.GetFileNameWithoutExtension(path);
        if (Helpers.TryEnumerateFileSystemEntries(path, "*", out var entryes, SearchOption.TopDirectoryOnly))
        {
            score = MathPatterns(entryes);
        }
        return score > ScoreTrashold;
    }

    internal override string GetAppName(string path)
    {
        return "";
    }
    internal override string GetBranch(string path)
    {
        //throw new NotImplementedException();
        return "";
    }
    internal override string GetDomenName(string path)
    {
        //throw new NotImplementedException();
        return "";
    }
    internal override string GetVersion(string path)
    {
        //throw new NotImplementedException();
        return "";
    }
    internal override Candidate GetInfo(string path)
    {
        return new Candidate()
        {
            AppName = GetAppName(path),
            Path = path
        };
    }

    int MathPatterns(IEnumerable<string> entryes)
    {
        int score = 0;
        foreach (var entry in entryes)
        {
            foreach (var pattern in Patterns)
            {
                int target = pattern.RequiredItems?.Count ?? 0;
                int matches = pattern.RequiredItems?.Count(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? 0;
                if (matches == target && target != 0)
                    score += 100;

                if (pattern.AnyRequiredItems?.Any(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? false)
                    score += 100;

                target = pattern.OptionalItems?.Count ?? 0;
                matches = pattern.OptionalItems?.Count(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? 0;
                if (target != 0)
                    score += (int)(100 * matches / target);
            }
        }
        return score;
    }
}

/// <summary>
/// 
/// </summary>
//internal class WindowsAppsDetector : ADetector
//{
//    Dictionary<string, DetectionPattern> CasheDetection { get; init; } = new();

//    internal WindowsAppsDetector(List<DetectionPattern> patterns)
//    {
//        Patterns = patterns;
//    }
//    internal override bool Can_Handle(string path)
//    {
//        return path.Contains("WindowsApps\\");
//    }

//    internal override string GetAppName(string path)
//    {
//        var pattern = CasheDetection[path];
//        var mathes = RAppName.Match(path);
//        var name = mathes.Groups[1].Value;
//        return name;
//    }

//    internal override string GetBranch(string path)
//    {
//        var mathes = RBranch.Match(path);
//        var name = mathes.Groups[1].Value;
//        return name;
//    }

//    internal override string GetDomenName(string path)
//    {
//        var mathes = RDomain.Match(path);
//        var name = mathes.Groups[1].Value;
//        return name;
//    }

//    internal override string GetVersion(string path)
//    {
//        return Tokenizer.GetVersion(path);
//    }

//    internal override Candidate GetInfo(string path)
//    {
//        return new Candidate()
//        {
//            AppName = GetAppName(path),
//            Version = GetVersion(path),
//            Domen = GetDomenName(path),
//            Branch = GetBranch(path)
//        };
//    }

//    internal override bool IsDetected(string path) => false;
//}

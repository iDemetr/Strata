using System;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Scaners.Factory;

internal static class DetectorsChain
{
    static List<ADetector> Detectors { get; } = new List<ADetector>();

    static Dictionary<string, ADetector> CacheDectors { get; } = new();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="scanner"></param>
    static internal void SetDetector(ADetector scanner)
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
    static internal ADetector? Get(string path, out int score)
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
    Dictionary<string, DetectionPattern> CasheDetection { get; init; } = new();

    internal PatternDetector(List<DetectionPattern> patterns, int priority, string? targetRoot = null)
    {
        Patterns = patterns;
        Priority = priority;
        TargetRoot = targetRoot ?? "\\";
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
        if (CasheDetection.ContainsKey(path))
            return true;

        foreach (var pattern in Patterns)
        {
            if (MathPattern(path, pattern))
            {
                CasheDetection.Add(path, pattern);
                score = ScoreTrashold;
                return true;
            }
        }
        return false;
    }
    internal override string GetAppName(string path)
    {
        var pattern = CasheDetection[path];
        if (pattern.NamePatterns is not null)
        {
            foreach (var str_regex in pattern.NamePatterns)
            {
                var res = Regex.Match(path, str_regex);
                if (res.Success)
                {
                    return res.Value;
                }
            }
        }
        return "";
    }
    internal override string GetBranch(string path)
    {
        var pattern = CasheDetection[path];
        if (pattern.BranchPatterns is not null)
        {
            foreach (var str_regex in pattern.BranchPatterns)
            {
                var res = Regex.Match(path, str_regex);
                if (res.Success)
                {
                    return res.Value;
                }
            }
        }
        return "";
    }
    internal override string GetDomenName(string path)
    {
        var pattern = CasheDetection[path];
        if (pattern.DomenPatterns is not null)
        {
            foreach (var str_regex in pattern.DomenPatterns)
            {
                var res = Regex.Match(path, str_regex);
                if (res.Success)
                {
                    return res.Value;
                }
            }
        }
        return "";
    }
    internal override string GetVersion(string path)
    {
        var pattern = CasheDetection[path];
        //foreach (var str_regex in )
        if (pattern.VersionFilePattern is not null)
        {
            var res = Regex.Match(path, pattern.VersionFilePattern);
            if (res.Success)
            {
                return res.Value;
            }
        }
        return "";
    }
    internal override Candidate GetInfo(string path)
    {
        return new Candidate()
        {
            AppName = GetAppName(path),
            Branch = GetBranch(path),
            Version = GetVersion(path),
            Domen = GetDomenName(path),
            Path = path
        };
    }

    bool MathPattern(string path, DetectionPattern patterns)
    {
        if (patterns.RequiredItems is not null)
        {
            var matches = UniqMath(path, patterns.RequiredItems);
            var assert = matches == patterns.RequiredItems.Count;
            if (assert)
                return true;
        }

        if (patterns.AnyRequiredItems is not null)
        {
            var matches = UniqMath(path, patterns.AnyRequiredItems);
            var assert = matches > 0;
            if (assert)
                return true;
        }

        if (patterns.OptionalItems is not null)
        {
            double matches = UniqMath(path, patterns.OptionalItems);
            var assert = matches / patterns.OptionalItems.Count > 0.5;
            if (assert)
                return true;
        }

        return false;
    }
}

internal class AppDetector : ADetector
{
    Dictionary<string, List<DetectionPattern>> CacheDetection = new();

    internal AppDetector(List<DetectionPattern> patterns, int priority, string? workingRoot = null)
    {
        Patterns = patterns;
        Priority = priority;
        TargetRoot = workingRoot ?? "\\";
        ScoreTrashold = 100;
    }

    internal override bool Can_Handle(string path)
    {
        // TODO: временно, нужно проверять наперед (что внутри пути) а не сам путь?
        // Возможно, стоит пройтись по шаблонам.
        return path.Contains(TargetRoot);
    }

    internal override bool IsDetected(string path, out int score)
    {
        if (CacheDetection.ContainsKey(path))
        {
            score = ScoreTrashold;
            return true;
        }

        var name = Path.GetFileNameWithoutExtension(path);
        score = 0;
        foreach (var pattern in Patterns)
        {
            var match_score = MathPattern(path, pattern, name);
            if (match_score > 0)
            {
                if (!CacheDetection.ContainsKey(path))
                    CacheDetection.Add(path, new());

                score += match_score;
                CacheDetection[path].Add(pattern);
            }

            if (score > ScoreTrashold)
                return true;
        }

        return false;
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

    int MathPattern(string path, DetectionPattern patterns, string name)
    {
        int score = 0;
        if (patterns.RequiredItems is not null)
        {
            var matches = UniqMath(path, patterns.RequiredItems);
            var assert = matches == patterns.RequiredItems.Count;
            if (assert)
                score += 100;
        }

        if (patterns.AnyRequiredItems is not null)
        {
            var assert = EnumirateMath(path, patterns.AnyRequiredItems).Any();
            if (assert)
                score += 70;
        }

        if (patterns.OptionalItems is not null)
        {
            double matches = UniqMath(path, patterns.OptionalItems);
            double percents = matches / patterns.OptionalItems.Count;
            score += (int)(100 * percents);
        }

        //try
        //{
        //    if (Directory.EnumerateFiles(path, $"*{name}*", SearchOption.AllDirectories).Any())
        //        score += 300;
        //}
        //catch (Exception e)
        //{
        //}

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

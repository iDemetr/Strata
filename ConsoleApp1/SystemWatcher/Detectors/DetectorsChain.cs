using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors;

internal class DetectorsChain
{
    List<DetectorBase> Detectors { get; } = new List<DetectorBase>();

    Dictionary<string, DetectorBase> CacheDectors { get; } = new();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="scanner"></param>
    internal void SetDetector(DetectorBase scanner)
    {
        Detectors.Add(scanner);
        // Сортируем по приоритету
        //Detectors.Sort(x => x.Priority);
    }

    /// <summary>
    /// Возвращет подходящий парсер репозитория
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    internal DetectorBase? Get(string path, out int score)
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

internal class PatternDetector : DetectorBase
{
    internal PatternDetector(List<DetectionPattern> patterns, int priority, int scoreTrashold = 100, string? targetRoot = null)
        : base(priority, scoreTrashold, targetRoot ?? "\\")
    {
        Patterns = patterns;
    }

    internal override bool Can_Handle(string path)
    {
        // Формируем перечень допустимых паттернов, допускающих работу с корнем
        var hasPatterns = Patterns.Any(x => x.RequiredRoot != null ? Regex.IsMatch(path, x.RequiredRoot) : true);

        return path.Contains(TargetRoot) && hasPatterns;
    }

    internal override bool IsDetected(string path, out int score)
    {
        score = 0;
        if (Helpers.TryEnumerateFileSystemEntries(path, "*", out var entryes, SearchOption.TopDirectoryOnly))
        {
            score = MathPatterns(entryes, path);
        }
        return score > ScoreTrashold;
    }

    int MathPatterns(IEnumerable<string> entryes, string root)
    {
        // Формируем перечень допустимых паттернов, допускающих работу с корнем
        var patterns = Patterns.Where(x => x.RequiredRoot != null ? Regex.IsMatch(root, x.RequiredRoot) : true);
        
        int score = 0;
        foreach (var entry in entryes)
        {
            foreach (var pattern in patterns)
            {
                int target = pattern.RequiredItems?.Count ?? -1;
                int matches = pattern.RequiredItems?.Count(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? -1;
                if (matches == target)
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

internal class AppDetector : DetectorBase
{
    internal AppDetector(List<DetectionPattern> patterns, int priority, int scoreTrashold = 100, string? targetRoot = null)
        : base(priority, scoreTrashold, targetRoot ?? "\\")
    {
        Patterns = patterns;
    }

    internal override bool Can_Handle(string path)
    {
        // Формируем перечень допустимых паттернов, допускающих работу с корнем
        var hasPatterns = Patterns.Any(x => x.RequiredRoot != null ? Regex.IsMatch(path, x.RequiredRoot) : true);

        return path.Contains(TargetRoot) && hasPatterns;
    }

    internal override bool IsDetected(string path, out int score)
    {
        score = 0;
        if (Helpers.TryEnumerateFileSystemEntries(path, "*", out var entryes, SearchOption.TopDirectoryOnly))
        {
            score = ScoreMath(entryes, path);
        }
        return score > ScoreTrashold;
    }

    int ScoreMath(IEnumerable<string> entryes, string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        int score = 0;

        // Формируем перечень допустимых паттернов, допускающих работу с корнем
        var patterns = Patterns.Where(x => x.RequiredRoot != null ? Regex.IsMatch(path, x.RequiredRoot) : true);
        var detected = MathPatterns(entryes, name, patterns, out var nameMatch);

        foreach (var item in detected)
        {
            Console.WriteLine(name + ":" + item.Type + " " + item.PatternIdentifier);
            
            if (item.Type == TypeDetection.Application || item.Type == TypeDetection.Install)
                score += 200;
            else if (item.Type == TypeDetection.Uninstaller)
                score += 200;
            else if (item.Type == TypeDetection.Executers)
                score += 100;
            else 
                score += 50;
        }

        return score;
    }

    HashSet<DetectionPattern> MathPatterns(IEnumerable<string> entryes, string folderName, IEnumerable<DetectionPattern> patterns, out bool nameMatch)
    {
        IEnumerable<string> folderTokens = Tokenizer.Tokenize(folderName);
        folderTokens = folderTokens.Where(x => x.Length > 2);

        nameMatch = false;
        var detected = new HashSet<DetectionPattern>();

        foreach (var entry in entryes)
        {
            foreach (var tmplt in patterns)
            {
                int target = tmplt.RequiredItems?.Count ?? -1;
                int matches = tmplt.RequiredItems?.Count(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? -1;
                if (matches != target)
                    continue;

                if (!(tmplt.AnyRequiredItems?.Any(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? true))
                    continue;

                target = tmplt.OptionalItems?.Count ?? -1;
                matches = tmplt.OptionalItems?.Count(x => Regex.IsMatch(entry, x, RegexOptions.IgnoreCase)) ?? -1;
                if (matches / target < 0.5)
                    continue;

                detected.Add(tmplt);
                break;
            }

            if (!nameMatch)
            {
                var nameEntry = Path.GetFileName(entry);
                nameMatch = folderTokens.Any(x => nameEntry.Contains(x));
            }
        }

        return detected;
    }
}
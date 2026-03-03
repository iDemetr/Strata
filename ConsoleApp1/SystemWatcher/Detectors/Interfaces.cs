using System;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.Interfaces;

internal sealed class Detector
{
    public string Id { get; }
    public IReadOnlyList<PatternRule> Rules { get; }

    public double Threshold { get; }

    public Detector(string id, IEnumerable<PatternRule> rules, double threshold = 0.6)
    {
        Id = id;
        Rules = rules.ToList();
        Threshold = threshold;
    }

    public double Evaluate(DirectoryEvidence evidence)
    {
        return Rules.Sum(r => PatternEvaluator.Evaluate(r, evidence));
    }

    public bool IsMatch(DirectoryEvidence evidence, out double score)
    {
        score = Evaluate(evidence);
        return score >= Threshold;
    }
}

internal static class PatternEvaluator
{
    public static double Evaluate(PatternRule rule, DirectoryEvidence evidence)
    {
        if (rule.RootConstraint != null &&
            !rule.RootConstraint.IsMatch(evidence.Path))
            return 0;

        if (!MatchAll(rule.Required, evidence))
            return 0;

        if (!MatchAny(rule.AnyRequired, evidence))
            return 0;

        double optionalScore = EvaluateOptional(rule.Optional, evidence);

        return optionalScore * rule.Weight;
    }

    static bool MatchAll(Regex[] rules, DirectoryEvidence ev)
    {
        if (rules.Length == 0)
            return true;

        return rules.All(r => ev.Entries.Any(e => r.IsMatch(e)));
    }

    static bool MatchAny(Regex[] rules, DirectoryEvidence ev)
    {
        if (rules.Length == 0)
            return true;

        return rules.Any(r => ev.Entries.Any(e => r.IsMatch(e)));
    }

    static double EvaluateOptional(Regex[] rules, DirectoryEvidence ev)
    {
        if (rules.Length == 0)
            return 1.0;

        int matched = rules.Count(r => ev.Entries.Any(e => r.IsMatch(e)));

        return (double)matched / rules.Length;
    }
}

internal sealed class DirectoryIndex
{
    public string RootPath { get; }

    public IReadOnlyList<string> Files { get; }
    public IReadOnlyList<string> Directories { get; }

    public ILookup<string, string> ExtensionIndex { get; }

    public DirectoryIndex(string root, IEnumerable<string> entries)
    {
        RootPath = root;

        var list = entries.ToList();

        Files = list.Where(File.Exists).ToList();
        Directories = list.Where(Directory.Exists).ToList();

        ExtensionIndex = Files
            .Select(f => Path.GetExtension(f).ToLowerInvariant())
            .ToLookup(ext => ext);
    }
}

internal sealed class DirectorySnapshot
{
    public string Path { get; }

    public IReadOnlyList<string> Files { get; }
    public IReadOnlyList<string> Directories { get; }

    public IReadOnlyDictionary<string, int> ExtensionCounts { get; }

    public DirectorySnapshot(string path, IEnumerable<string> files, IEnumerable<string> dirs)
    {
        Path = path;
        Files = files.ToList();
        Directories = dirs.ToList();

        ExtensionCounts = Files
            .GroupBy(f => System.IO.Path.GetExtension(f).ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Count());
    }
}

internal sealed class DirectoryEvidence
{
    public string Path { get; }
    public string Name { get; }

    public IReadOnlyList<string> Entries { get; }

    public DirectoryEvidence(string path, IEnumerable<string> entries)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path) ?? "";
        Entries = entries.ToList();
    }
}

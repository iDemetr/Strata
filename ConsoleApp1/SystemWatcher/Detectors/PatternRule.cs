using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors;

internal interface IRule
{
    double Evaluate(DirectoryIndex index);
}

internal sealed class HasExtensionRule : IRule
{
    readonly string Ext;
    readonly int MinCount;

    public HasExtensionRule(string ext, int minCount = 1)
    {
        Ext = ext.ToLowerInvariant();
        MinCount = minCount;
    }

    public double Evaluate(DirectoryIndex index)
    {
        int count = index.ExtensionIndex[Ext].Count();

        if (count >= MinCount)
            return 1.0;

        return 0;
    }
}

internal sealed class RegexRule : IRule
{
    readonly Regex Regex;

    public RegexRule(string pattern)
    {
        Regex = new Regex(pattern,
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    public double Evaluate(DirectoryIndex index)
    {
        return index.Files.Any(f => Regex.IsMatch(f))
            ? 1.0
            : 0;
    }
}

internal sealed class AndRule : IRule
{
    readonly IRule[] Rules;

    public AndRule(params IRule[] rules)
        => Rules = rules;

    public double Evaluate(DirectoryIndex index)
    {
        double total = 0;

        foreach (var r in Rules)
        {
            var score = r.Evaluate(index);
            if (score == 0)
                return 0;

            total += score;
        }

        return total / Rules.Length;
    }
}

internal sealed class OrRule : IRule
{
    readonly IRule[] Rules;

    public OrRule(params IRule[] rules)
        => Rules = rules;

    public double Evaluate(DirectoryIndex index)
    {
        return Rules.Max(r => r.Evaluate(index));
    }
}

internal sealed class PatternRule
{
    public string Id { get; }
    public TypeDetection Type { get; }

    public Regex[] Required { get; }
    public Regex[] AnyRequired { get; }
    public Regex[] Optional { get; }

    public Regex? RootConstraint { get; }

    public double Weight { get; }

    public PatternRule(
        string id,
        TypeDetection type,
        IEnumerable<string>? required = null,
        IEnumerable<string>? anyRequired = null,
        IEnumerable<string>? optional = null,
        string? rootConstraint = null,
        double weight = 1.0)
    {
        Id = id;
        Type = type;

        Required = Compile(required);
        AnyRequired = Compile(anyRequired);
        Optional = Compile(optional);

        RootConstraint = rootConstraint != null
            ? new Regex(rootConstraint, RegexOptions.IgnoreCase | RegexOptions.Compiled)
            : null;

        Weight = weight;
    }

    static Regex[] Compile(IEnumerable<string>? patterns)
    {
        if (patterns == null)
            return Array.Empty<Regex>();

        return patterns
            .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled))
            .ToArray();
    }
}


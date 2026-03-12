using ConsoleApp1.SystemWatcher.Interfaces;
using System.Text.RegularExpressions;

namespace ConsoleApp1.SystemWatcher.Detectors.Rules;

internal sealed class EntityRules
{
    public string Id { get; }
    public TypeDetection Type { get; }
    public int Priority { get; }
    public double Threshold { get; }

    readonly List<IRuleNode> Rules = new();

    public EntityRules(string id, TypeDetection type, int priority, double threshold = 0.6, params IRuleNode[] rules)
    {
        Id = id;
        Type = type;
        Threshold = threshold;
        Priority = priority;
        Rules.AddRange(rules);
    }

    public EntityRules Register(IRuleNode rule)
    {
        Rules.Add(rule);
        return this;
    }

    public DetectionResult? Evaluate(RuleContext context)
    {
        if (Rules.Count == 0)
            return null;

        double raw = 0, max = 0;

        foreach (var rule in Rules)
        {
            if (context.Phase < rule.MinPhase)
                continue;

            max += rule.Weight;

            var value = rule.Evaluate(context);

            if (context.Phase == ExecutionPhase.Shallow && value == 0)
                return null; // агрессивный early stop

            raw += value;
        }

        double normalized = raw / max;

        if (normalized < Threshold)
            return null;

        return new DetectionResult
        {
            EntityId = Id,
            Type = Type,
            Evidence = context.Evidence,
            Priority = this.Priority,
            Score = normalized,
            RawScore = raw
        };
    }

    public bool Match(string value, out List<Match> mathes)
    {
        mathes = new();
        if (Rules.Count == 0)
            return false;

        foreach (var rule in Rules)
        {
            if(rule.Match(value, out var math))
            {
                mathes.AddRange(math);
            }
            else 
                return false;
        }
        return true;
    }
}
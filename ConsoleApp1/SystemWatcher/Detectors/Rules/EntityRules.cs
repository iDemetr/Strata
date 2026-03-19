
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors.Rules;

internal sealed class EntityRules
{
    public string Id { get; }
    public TypeDetection Type { get; }
    public int Priority { get; }
    public double Threshold { get; }

    readonly AndRule Rules;

    public EntityRules(string id, TypeDetection type, int priority, double threshold = 0.6, params IRuleNode[] rules)
    {
        Id = id;
        Type = type;
        Threshold = threshold;
        Priority = priority;
        Rules = new(rules: rules);
    }

    //public EntityRules Register(IRuleNode rule)
    //{
    //    Rules.Add(rule);
    //    return this;
    //}

    public DetectionResult? Evaluate(RuleContext context)
    {
        double normalized = Rules.Evaluate(context);
        if (normalized < Threshold)
            return null;

        return new DetectionResult
        {
            EntityId = Id,
            Type = Type,
            Evidence = context.Evidence,
            Priority = this.Priority,
            Score = normalized
        };
    }

    public bool Match(string value, out List<Match> mathes) => Rules.Match(value, out mathes);
}

using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors.Rules;

internal sealed class EntityRules
{
    public string Id            { get; init; }
    public TypeDetection Type   { get; init; }
    public int Priority         { get; init; }
    public double Threshold     { get; init; } = 0.6;

    readonly AndRule Rules;

    public EntityRules(string id, TypeDetection type, int priority, params IRuleNode[] rules)
    {
        Id = id;
        Type = type;
        Priority = priority;
        Rules = new(rules);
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

class EntityRulesPriorityComparer(bool reverse = false) : IComparer<EntityRules>
{
    readonly bool Reverse = reverse;

    public int Compare(EntityRules? x, EntityRules? y)
    {
        if (x is null || y is null)
            throw new ArgumentException($"Некорректное значение одного из параметров: {x}, {y}");
        
        return x.Priority.CompareTo(y.Priority) * (Reverse ? -1 : 1);
    }
}
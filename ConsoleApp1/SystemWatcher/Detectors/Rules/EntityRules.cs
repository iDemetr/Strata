using ConsoleApp1.SystemWatcher.Interfaces;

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

        double raw = 0;
        double max = 0;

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

        if (max == 0)
            return null;

        double normalized = raw / max;

        if (normalized < Threshold)
            return null;

        // penalty: если найден только 1 слабый сигнал
        //if (normalized < 0.4 && context.Phase == ExecutionPhase.Deep)
            //normalized *= 0.5;

        return new DetectionResult
        {
            EntityId = Id,
            Type = Type,
            Priority = this.Priority,
            Score = normalized,
            RawScore = raw
        };
    }
}
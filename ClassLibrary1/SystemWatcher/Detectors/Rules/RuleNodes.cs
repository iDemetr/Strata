
using System.Data;
using System.Text.RegularExpressions;

using CORE.SystemWatcher.Interfaces;

namespace CORE.SystemWatcher.Detectors.Rules;

internal interface IRuleNode
{
    double Weight { get; }
    ExecutionPhase MinPhase { get; }
    double Evaluate(RuleContext context);
    bool Match(string context, out List<Match> matches);
}

internal abstract class RuleNodeBase : IRuleNode
{
    public double Weight { get; init; }
    public ExecutionPhase MinPhase { get; init; }

    protected RuleNodeBase(double weight, ExecutionPhase minPhase)
    {
        Weight = weight;
        MinPhase = minPhase;
    }

    public double Evaluate(RuleContext context)
    {
        if (context.Phase < MinPhase)
            return 0;

        return EvaluateInternal(context) * Weight;
    }

    public bool Match(string context, out List<Match> matches)
    {
        return MatchInternal(context, out matches);
    }

    protected abstract double EvaluateInternal(RuleContext context);
    protected abstract bool MatchInternal(string context, out List<Match> matches);

    public static Regex[] Compile(IEnumerable<string> patterns) => [.. patterns.Select(Compile)];
    public static Regex Compile(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
}

// --------------------------------------------------------------------------------------------------------------------

internal sealed class RequireRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public RequireRegex(params string[] patterns) : base(1, ExecutionPhase.Shallow)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        return Patterns.Any(p => !entries.Any(e => p.IsMatch(e)))
            ? 0
            : 1.0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        MatchCollection res;
        foreach (var pattern in Patterns)
        {
            res = pattern.Matches(context);
            if (res.Count == 0)
                return false;
            
            matches.AddRange(res);            
        }
        return true;
    }
}

internal sealed class RequireAnyRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public RequireAnyRegex(params string[] patterns) : base(1.0, ExecutionPhase.Shallow)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        return Patterns.Any(p => entries.Any(e => p.IsMatch(e)))
            ? 1.0 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        MatchCollection res;
        foreach (var pattern in Patterns)
        {
            res = pattern.Matches(context);
            if (res.Count != 0)
                matches.AddRange(res);
        }
        return matches.Count > 0;
    }
}

internal sealed class OptionalRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public OptionalRegex(params string[] patterns) : base(1, ExecutionPhase.Shallow)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        int matched = Patterns.Count(p => entries.Any(e => p.IsMatch(e)));

        // Возвращаем не абсолютный ноль, чтобы не руинить матч - т.к. эти правила опциональны
        return matched < 0.01 
            ? 0.001 
            : Math.Min(1, matched / Patterns.Length);
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        MatchCollection res;
        foreach (var pattern in Patterns)
        {
            res = pattern.Matches(context);
            if (res.Count != 0)
                matches.AddRange(res);
        }

        return matches.Count > 0;
    }
}

internal sealed class PathRegex : RuleNodeBase
{
    readonly Regex Regex;

    public PathRegex(string pattern) : base(1, ExecutionPhase.Shallow)
    {
        Regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Regex.IsMatch(context.Evidence.Path) 
            ? 1.0 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = null;
        var val = Regex.Match(context);
        
        if (!val.Success)
            return false;

        matches = [val];
        return true;
    }
}

internal sealed class RootRegex : RuleNodeBase
{
    readonly Regex Regex;

    public RootRegex(string pattern) : base(1, ExecutionPhase.Shallow)
    {
        Regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Regex.IsMatch(context.Evidence.Name) 
            ? 1.0 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = null;
        var val = Regex.Match(context);
        
        if (!val.Success)
            return false;

        matches = [val];
        return true;
    }
}

internal sealed class HasExtensionRule : RuleNodeBase
{
    private readonly string Ext;
    private readonly int MinCount;

    public HasExtensionRule(string ext, int minCount = 1) : base(1, ExecutionPhase.Shallow)
    {
        Ext = ext.ToLowerInvariant();
        MinCount = minCount;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        int count = entries.Count(x => new FileInfo(x).Extension == Ext);
        return count >= MinCount 
            ? 1.0 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = null;
        var val = context.Contains(Ext);
        if (!val)
            return false;

        //matches.Add(context);
        return true;
    }
}

// --------------------------------------------------------------------------------------------------------------------

internal sealed class EntriesRule : RuleNodeBase
{
    private readonly IRuleNode[] Rules;

    public EntriesRule(params IRuleNode[] rules) : base(1, ExecutionPhase.Shallow)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        if (Rules.Length == 0)
            return 0;

        double raw = 0, max = 0;

        foreach (var rule in Rules)
        {
            if (context.Phase < rule.MinPhase)
                continue;

            var score = 0.0;
            foreach (var item in context.Evidence.Entries)
            {
                var childContext = new RuleContext
                {
                    Evidence = new DirectoryEvidence(item, context.Evidence.Root, null),
                    Phase = context.Phase
                };
                
                score += rule.Evaluate(childContext);
            }

            if (context.Phase == ExecutionPhase.Shallow && score < 0.1)
                return 0; // агрессивный early stop

            max += rule.Weight;
            raw += score;
        }
        return raw / max;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        throw new NotImplementedException();
    }
}

internal sealed class RegexRule : RuleNodeBase
{
    private readonly Regex Regex;

    public RegexRule(string pattern) : base(1, ExecutionPhase.Shallow)
    {
        Regex = Compile(pattern);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        return entries.Any(x => Regex.IsMatch(x)) 
            ? 1.0 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = null;
        var val = Regex.Match(context);

        if (!val.Success)
            return false;

        matches = [val];
        return true;
    }
}

internal sealed class AndRule : RuleNodeBase
{
    private readonly IRuleNode[] Rules;

    public AndRule(params IRuleNode[] rules) : base(1, ExecutionPhase.Shallow)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        if (Rules.Length == 0)
            return 0;

        double raw = 0, max = 0;

        foreach (var rule in Rules)
        {
            if (context.Phase < rule.MinPhase)
                continue;

            var score = rule.Evaluate(context);
            if (context.Phase == ExecutionPhase.Shallow && score == 0)
                return 0; // агрессивный early stop

            max += rule.Weight;
            raw += score;
        }
        return raw / max;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        foreach (var item in Rules)
        {
            if (item.Match(context, out var math))
            {
                matches.AddRange(math);
            }
            else
                return false;
        }

        return Rules.Length != 0;
    }
}

internal sealed class OrRule : RuleNodeBase
{
    private readonly RuleNodeBase[] Rules;

    public OrRule( params RuleNodeBase[] rules) : base(1, ExecutionPhase.Shallow)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        double max = 0, maxWeight = 0;

        foreach (var r in Rules)
        {
            var score = r.Evaluate(context);
            if (score > max)
            {
                max = score;
                maxWeight = r.Weight;
            }
        }
        return maxWeight > 0 
            ? max / maxWeight 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        foreach (var item in Rules)
        {
            if (item.Match(context, out var math))
            {
                matches.AddRange(math);
            }
        }

        return matches.Count > 0;
    }
}

internal sealed class OptionalRule : RuleNodeBase
{
    readonly RuleNodeBase[] Rules;

    public OptionalRule(params RuleNodeBase[] rules) : base(1, ExecutionPhase.Shallow)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        var matched = Rules.Sum(r => r.Evaluate(context));

        // Возвращаем не абсолютный ноль, чтобы не руинить матч - т.к. эти правила опциональны
        return matched < 0.01
            ? 0.001
            : Math.Min(1, matched / Rules.Length);
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = new();
        foreach (var item in Rules)
        {
            if (item.Match(context, out var math))
            {
                matches.AddRange(math);
            }
        }

        return matches.Count > 0;
    }
}

internal sealed class NotRule : RuleNodeBase
{
    private readonly RuleNodeBase Inner;

    public NotRule(RuleNodeBase inner) : base(1, ExecutionPhase.Shallow)
    {
        Inner = inner;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Inner.Evaluate(context) > 0 
            ? 0 
            : 1.0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        throw new NotSupportedException("Not Match Rule не поддерживается");
    }
}

internal sealed class RootRule : RuleNodeBase
{
    readonly RuleNodeBase[] Rules;

    public RootRule(params RuleNodeBase[] rules) : base(1, ExecutionPhase.Shallow)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Rules.Any(r=>r.Match(context.Evidence.Name, out _)) 
            ? 1 
            : 0;
    }

    protected override bool MatchInternal(string context, out List<Match> matches)
    {
        matches = [];
        foreach (var r in Rules)
        {
            if (r.Match(context, out var math))
            {
                matches.AddRange(math);
            }
        }

        return matches.Count > 0;
    }

} 

// --------------------------------------------------------------------------------------------------------------------


using System.Data;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Detectors.Rules;

internal interface IRuleNode
{
    double Weight { get; }
    ExecutionPhase MinPhase { get; }
    double Evaluate(RuleContext context);
}

internal abstract class RuleNodeBase : IRuleNode
{
    public double Weight { get; }
    public ExecutionPhase MinPhase { get; }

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

    protected abstract double EvaluateInternal(RuleContext context);

    public static Regex[] Compile(IEnumerable<string> patterns)
        => patterns.Select(p =>
            new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled))
            .ToArray();
}

internal sealed class RequireRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public RequireRegex(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params string[] patterns)
        : base(weight, minPhase)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        foreach (var pattern in Patterns)
            if (!entries.Any(e => pattern.IsMatch(e)))
                return 0;

        return 1.0;
    }
}

internal sealed class RequireAnyRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public RequireAnyRegex(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params string[] patterns)
        : base(weight, minPhase)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        return Patterns.Any(p => entries.Any(e => p.IsMatch(e)))
            ? 1.0 : 0;
    }
}

internal sealed class OptionalRegex : RuleNodeBase
{
    readonly Regex[] Patterns;

    public OptionalRegex(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params string[] patterns)
        : base(weight, minPhase)
    {
        Patterns = Compile(patterns);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        int matched = Patterns.Count(p => entries.Any(e => p.IsMatch(e)));

        // Возвращаем не абсолютный ноль, чтобы не руинить матч - т.к. эти правила опциональны
        return Patterns.Length == 0 || matched == 0 ? 0.001 : (double)matched / Patterns.Length;
    }
}

internal sealed class RootPathRegex : RuleNodeBase
{
    readonly Regex Regex;

    public RootPathRegex(string pattern, double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow)
        : base(weight, minPhase)
    {
        Regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Regex.IsMatch(context.Evidence.Path) ? 1.0 : 0;
    }
}

internal sealed class HasExtensionRule : RuleNodeBase
{
    private readonly string Ext;
    private readonly int MinCount;

    public HasExtensionRule(string ext, int minCount = 1, double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow)
        : base(weight, minPhase)
    {
        Ext = ext.ToLowerInvariant();
        MinCount = minCount;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        int count = entries.Where(x=>new FileInfo(x).Extension == Ext).Count();
        return count >= MinCount ? 1.0 : 0;
    }
}

internal sealed class RegexRule : RuleNodeBase
{
    private readonly Regex Regex;

    public RegexRule(string pattern, double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow)
        : base(weight, minPhase)
    {
        Regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        return entries.Any(x => Regex.IsMatch(x)) ? 1.0 : 0;
    }
}

internal sealed class AndRule : RuleNodeBase
{
    private readonly RuleNodeBase[] Rules;

    public AndRule(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params RuleNodeBase[] rules)
        : base(weight, minPhase)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        double total = 0;
        foreach (var r in Rules)
        {
            var score = r.Evaluate(context);
            if (score == 0)
                return 0;

            total += score;
        }

        return Rules.Length > 0 ? Math.Min(1, total / Rules.Length) : 0;
    }
}

internal sealed class OrRule : RuleNodeBase
{
    private readonly RuleNodeBase[] Rules;

    public OrRule(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params RuleNodeBase[] rules)
        : base(weight, minPhase)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        double max = 0;
        double maxWeight = 0;
        foreach (var r in Rules)
        {
            var score = r.Evaluate(context);
            if (score > max)
            {
                max = score;
                maxWeight = r.Weight;
            }
        }

        return maxWeight > 0 ? max / maxWeight : 0;
    }
}

internal sealed class NotRule : RuleNodeBase
{
    private readonly RuleNodeBase Inner;

    public NotRule(RuleNodeBase inner, double weight = 1.0)
        : base(weight, ExecutionPhase.Shallow)
    {
        Inner = inner;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        return Inner.Evaluate(context) > 0 ? 0 : 1.0;
    }
}

internal sealed class OptionalRule : RuleNodeBase
{
    readonly RuleNodeBase[] Rules;

    public OptionalRule(double weight = 1.0, ExecutionPhase minPhase = ExecutionPhase.Shallow,
        params RuleNodeBase[] rules)
        : base(weight, minPhase)
    {
        Rules = rules;
    }

    protected override double EvaluateInternal(RuleContext context)
    {
        var entries = context.Evidence.Entries;
        var matched = Rules.Sum(r => r.Evaluate(context));

        // Возвращаем не абсолютный ноль, чтобы не руинить матч - т.к. эти правила опциональны
        return Rules.Length == 0 || matched < 0.01 ? 0.001 : Math.Min(1, matched / Rules.Length);
    }
}


using CORE.Logic.Detectors.Rules;
using CORE.Logic.Detectors.Interfaces;

namespace CORE.Logic.Detectors;

internal sealed class DetectionEngine
{
    List<EntityRules> EntityDetectors { get; init; } = new();

    public void Register(EntityRules set) {
        EntityDetectors.Add(set);
        EntityDetectors.Sort(new EntityRulesPriorityComparer(reverse:true));
    }

    public DetectionResult? Evaluate(DirectoryEvidence evidence, ExecutionPhase phase) =>
        Explain(evidence, phase).Match;

    public DetectionDecision Explain(DirectoryEvidence evidence, ExecutionPhase phase)
    {
        var context = new RuleContext
        {
            Evidence = evidence,
            Phase = phase
        };

        var results = new List<DetectionResult>();
        foreach (var set in EntityDetectors)
        {
            if (set.Evaluate(context) is { } result)
                results.Add(result);
        }

        return ConflictResolver.Resolve(results);
    }
}

internal enum DetectionOutcome { NoMatch, Ambiguous, Matched }

// Candidates contains only detectors that passed their own thresholds.
// Their scores are rule weights, not probabilities of ownership.
internal readonly record struct DetectionDecision(
    DetectionOutcome Outcome, IReadOnlyList<DetectionResult> Candidates)
{
    public DetectionResult? Match => Outcome == DetectionOutcome.Matched ? Candidates[0] : null;
}

internal static class ConflictResolver
{
    private const double MinimumScoreGap = 0.1;

    public static DetectionDecision Resolve(IEnumerable<DetectionResult> results)
    {
        var ordered = results
            .OrderByDescending(r => r.Priority)
            .ThenByDescending(r => r.Score)
            .ToArray();

        if (ordered.Length == 0)
            return new(DetectionOutcome.NoMatch, ordered);

        if (ordered.Length > 1 && ordered[0].Priority == ordered[1].Priority &&
            ordered[0].Score - ordered[1].Score < MinimumScoreGap)
            return new(DetectionOutcome.Ambiguous, ordered);

        return new(DetectionOutcome.Matched, ordered);
    }
}

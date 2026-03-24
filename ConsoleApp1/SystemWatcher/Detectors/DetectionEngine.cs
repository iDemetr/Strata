
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.Detectors.Rules;

namespace ConsoleApp1.SystemWatcher.Detectors;

internal sealed class DetectionEngine
{
    List<EntityRules> EntityDetectors { get; init; } = new();

    public void Register(EntityRules set) {
        EntityDetectors.Add(set);
        EntityDetectors.Sort(new EntityRulesPriorityComparer(reverse:true));
    }

    public DetectionResult? Evaluate(DirectoryEvidence evidence, ExecutionPhase phase)
    {
        var context = new RuleContext
        {
            Evidence = evidence,
            Phase = phase
        };

        var results = new List<DetectionResult>();
        var lastPriopity = -1;

        foreach (var set in EntityDetectors)
        {
            // Остановка детекции, если сработал наиболее преоритетный детектор
            if (lastPriopity < set.Priority && results.Count > 0)
                break;
            
            var r = set.Evaluate(context);
            if (r != null)
                results.Add(r);

            lastPriopity = set.Priority;
        }

        return ConflictResolver.Resolve(results);
    }
}

internal static class ConflictResolver
{
    static readonly HashSet<(TypeDetection, TypeDetection)> Compatible =
    [
        (TypeDetection.Installer, TypeDetection.Data),
        (TypeDetection.Installer, TypeDetection.Binaries),
        (TypeDetection.Installer, TypeDetection.Executers)
    ];

    public static DetectionResult? Resolve(IEnumerable<DetectionResult> results)
    {
        var ordered = results
            .OrderByDescending(r => r.Priority)
            .ThenByDescending(r => r.Score)
            .ToList();

        if (ordered.Count == 0)
            return null;

        var top = ordered[0];

        // если приоритет одинаковый — сравниваем score
        var samePriority = ordered
            .Where(r => r.Priority == top.Priority)
            .ToList();

        if (samePriority.Count == 1)
            return top;

        var best = samePriority[0];
        var second = samePriority[1];

        if (Math.Abs(best.Score - second.Score) < 0.1)
            return null;

        return best;
    }
}
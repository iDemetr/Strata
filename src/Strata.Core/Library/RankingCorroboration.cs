using CORE.Plugins.Configuration;

namespace CORE.Library;

internal sealed class RankingCorroboration
{
    private readonly Dictionary<int, int> counts;

    internal RankingCorroboration(RankedExecutable[] baseline) =>
        counts = baseline.GroupBy(a => a.Score).ToDictionary(g => g.Key, g => g.Count());

    // Compare against the original evidence bands, including when several sources corroborate.
    internal bool CanBoost(RankedExecutable original, int totalBonus)
    {
        return original.Score > 0 &&
            counts.GetValueOrDefault(original.Score) == 1 &&
            !Enumerable.Range(1, totalBonus).Any(delta => counts.ContainsKey(original.Score + delta));
    }

    internal static bool IsInteractive(DiscoveryEntry entry, RankedExecutable option, PluginSettings? settings = null) =>
        entry.Disposition == DiscoveryDisposition.Product &&
        option.Role is not (ExecutableRole.Maintenance or ExecutableRole.ReleaseCandidate) &&
        option.Context is "Application" or "UI" or "Launcher" &&
        !DiscoverySignals.IsTechnicalContext(Path.GetDirectoryName(option.Path) ?? entry.Path, settings);
}

using CORE.Library;

namespace CORE.Indexing;

internal static class ShortcutRanking
{
    internal static LaunchRecommendation Apply(DiscoveryEntry entry, LaunchRecommendation original,
        LaunchRecommendation baseline, IndexedFileEvidenceLookup lookup)
    {
        if (!lookup.HasShortcuts) return baseline;
        var originals = original.Alternatives.ToDictionary(a => a.Path, StringComparer.OrdinalIgnoreCase);
        var corroboration = new RankingCorroboration(original.Alternatives);
        var changed = false;
        var alternatives = baseline.Alternatives.Select(option =>
        {
            if (!originals.TryGetValue(option.Path, out var initial) ||
                !RankingCorroboration.IsInteractive(entry, option) || initial.Score <= 0 ||
                !corroboration.CanBoost(initial, option.Score - initial.Score + 2))
                return option;
            var links = lookup.CurrentShortcuts(option.Path);
            if (links.Length == 0) return option;
            changed = true;
            return option with { Score = option.Score + 2,
                Reasons = [.. option.Reasons, "Current shortcut directly references this path: " + links[0] +
                    " (+2); installation identity remains unverified."] };
        }).ToArray();
        return changed ? LaunchRanking.Complete(LaunchRanking.Order(alternatives), baseline.PrincipalProcess) : baseline;
    }
}

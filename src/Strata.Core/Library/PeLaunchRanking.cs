using CORE.Plugins.Configuration;

namespace CORE.Library;

/// <summary>Corroborates launch hypotheses with self-reported PE fields, without reading files.</summary>
internal static class PeLaunchRanking
{
    internal static LaunchRecommendation Apply(DiscoveryEntry entry, LaunchRecommendation baseline,
        IReadOnlyDictionary<string, ExecutableMetadata> metadata) => Apply(entry, baseline, metadata, PluginSettings.Current);

    internal static LaunchRecommendation Apply(DiscoveryEntry entry, LaunchRecommendation baseline,
        IReadOnlyDictionary<string, ExecutableMetadata> metadata, PluginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(metadata);
        var product = DiscoverySignals.Normalize(DiscoverySignals.ProductStem(entry.Name, settings));
        if (product.Length == 0 || entry.Disposition != DiscoveryDisposition.Product)
            return baseline;

        var corroboration = new RankingCorroboration(baseline.Alternatives);
        var fields = metadata.GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
        var ranked = LaunchRanking.Order(baseline.Alternatives.Select(option =>
        {
            if (!fields.TryGetValue(option.Path, out var pe) || pe == null ||
                ExecutableMetadata.Clean(pe.Product) is not string peProduct ||
                peProduct != pe.Product ||
                DiscoverySignals.Normalize(peProduct) != product ||
                !TryOriginalStem(pe.OriginalFilename, out var original))
                return option;

            var stem = DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(option.Path));
            if (!SameArchitectureFamily(stem, original, settings)) return option;

            var eligible = RankingCorroboration.IsInteractive(entry, option, settings);
            if (eligible && option.Score > 0)
            {
                // A tie is a statement about the baseline evidence. Missing PE fields
                // cannot resolve it. Preserve all existing higher score boundaries too.
                if (!corroboration.CanBoost(option, 4))
                    return option;
                return option with { Score = option.Score + 4,
                    Reasons = [.. option.Reasons, "PE product and original filename corroborate this candidate (+4); identity remains unverified."] };
            }

            // Only the baseline's direct, otherwise name-unresolved product hypothesis
            // can be recovered. The low tier cannot outrank any supported name match.
            if (option.Score != 0 || option.Context != "Unresolved" ||
                option.Role != ExecutableRole.PossibleProduct ||
                !StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(option.Path), entry.Path) ||
                DiscoverySignals.IsTechnicalContext(Path.GetDirectoryName(option.Path) ?? entry.Path, settings) ||
                !DiscoverySignals.IsApplicationExecutable(option.Path, settings) ||
                DiscoverySignals.IsUnresolvedMaintenanceName(option.Path, entry.Name, settings) ||
                DiscoverySignals.IsAuxiliary(option.Path, settings) || DiscoverySignals.IsUpdater(option.Path, settings))
                return option;

            var shortStem = LaunchRanking.WithoutArchitecture(stem, settings);
            if (shortStem.Length < 5 || shortStem.Length >= product.Length ||
                !product.EndsWith(shortStem, StringComparison.Ordinal) ||
                LaunchRanking.IsSupportStem(stem, settings) ||
                LaunchRanking.StartsWithSupportName(product, settings) ||
                LaunchRanking.IsSupportRoleStem(product, settings) ||
                IsTechnicalName(shortStem, product, settings))
                return option;
            return option with { Context = "Application", Score = 10,
                Reasons = [.. option.Reasons, "PE product matches the folder and original filename corroborates a distinctive trailing product stem (+10); identity remains unverified."] };
        }));
        return LaunchRanking.Complete(ranked, baseline.PrincipalProcess);
    }

    private static bool TryOriginalStem(string? filename, out string stem)
    {
        stem = "";
        if (filename == null || ExecutableMetadata.Clean(filename) != filename ||
            filename.IndexOfAny(['/', '\\', ':']) >= 0 ||
            !filename.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        stem = DiscoverySignals.Normalize(filename[..^4]);
        return stem.Length > 0;
    }

    private static bool IsTechnicalName(string shortStem, string product, PluginSettings settings)
    {
        foreach (var name in settings.LaunchRanking.TechnicalNames)
            if (shortStem.EndsWith(name, StringComparison.Ordinal) ||
                product.StartsWith(name, StringComparison.Ordinal) || product.EndsWith(name, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool SameArchitectureFamily(string stem, string original, PluginSettings settings) =>
        stem.Length > 0 && (stem == original ||
            stem == LaunchRanking.WithoutArchitecture(original, settings) ||
            original == LaunchRanking.WithoutArchitecture(stem, settings));
}

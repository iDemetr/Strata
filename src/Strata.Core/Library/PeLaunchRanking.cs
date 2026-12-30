namespace CORE.Library;

/// <summary>Corroborates launch hypotheses with self-reported PE fields, without reading files.</summary>
internal static class PeLaunchRanking
{
    private static readonly string[] TechnicalNames =
    [
        "SERVICE",
        "LAUNCHER", "PLUGIN", "DRIVER", "RUNTIME", "INSTALLER", "UNINSTALL", "SETUP", "UPDATE",
        "UPDATER", "CLI", "CMD", "BASH", "SHELL", "CONSOLE", "SERVER", "EDITOR", "TOOLS", "TOOL", "HOST"
    ];

    internal static LaunchRecommendation Apply(DiscoveryEntry entry, LaunchRecommendation baseline,
        IReadOnlyDictionary<string, ExecutableMetadata> metadata)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(metadata);
        var product = DiscoverySignals.Normalize(DiscoverySignals.ProductStem(entry.Name));
        if (product.Length == 0 || entry.Disposition != DiscoveryDisposition.Product)
            return baseline;

        var scores = baseline.Alternatives.Where(a => a.Score > 0)
            .GroupBy(a => a.Score).ToDictionary(g => g.Key, g => g.Count());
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
            if (!SameArchitectureFamily(stem, original)) return option;

            var eligible = option.Context is "Application" or "UI" or "Launcher";
            if (eligible && option.Score > 0)
            {
                if (DiscoverySignals.IsTechnicalContext(Path.GetDirectoryName(option.Path) ?? entry.Path))
                    return option;
                // A tie is a statement about the baseline evidence. Missing PE fields
                // cannot resolve it. Preserve all existing higher score boundaries too.
                if (scores.GetValueOrDefault(option.Score) > 1 ||
                    Enumerable.Range(1, 4).Any(delta => scores.ContainsKey(option.Score + delta)))
                    return option;
                return option with { Score = option.Score + 4,
                    Reasons = [.. option.Reasons, "PE product and original filename corroborate this candidate (+4); identity remains unverified."] };
            }

            // Only the baseline's direct, otherwise name-unresolved product hypothesis
            // can be recovered. The low tier cannot outrank any supported name match.
            if (option.Score != 0 || option.Context != "Unresolved" ||
                option.Role != ExecutableRole.PossibleProduct ||
                !StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(option.Path), entry.Path) ||
                DiscoverySignals.IsTechnicalContext(Path.GetDirectoryName(option.Path) ?? entry.Path) ||
                !DiscoverySignals.IsApplicationExecutable(option.Path) ||
                DiscoverySignals.IsUnresolvedMaintenanceName(option.Path, entry.Name) ||
                DiscoverySignals.IsAuxiliary(option.Path) || DiscoverySignals.IsUpdater(option.Path))
                return option;

            var shortStem = LaunchRanking.WithoutArchitecture(stem);
            if (shortStem.Length < 5 || shortStem.Length >= product.Length ||
                !product.EndsWith(shortStem, StringComparison.Ordinal) ||
                LaunchRanking.IsSupportStem(stem) ||
                LaunchRanking.StartsWithSupportName(product) ||
                LaunchRanking.IsSupportRoleStem(product) ||
                TechnicalNames.Any(name => shortStem.EndsWith(name, StringComparison.Ordinal) ||
                    product.StartsWith(name, StringComparison.Ordinal) || product.EndsWith(name, StringComparison.Ordinal)))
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

    private static bool SameArchitectureFamily(string stem, string original) =>
        stem.Length > 0 && (stem == original ||
            stem == LaunchRanking.WithoutArchitecture(original) ||
            original == LaunchRanking.WithoutArchitecture(stem));
}

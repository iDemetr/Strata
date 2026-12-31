using CORE.Plugins.Configuration;

namespace CORE.Library;

public sealed record RankedExecutable(string Path, ExecutableRole Role, string Context, int Score, string[] Reasons);
public sealed record LaunchRecommendation(string? RecommendedTarget, string? PrincipalProcess, bool Tied,
    string Reason, RankedExecutable[] Alternatives);

/// <summary>Read-only hypotheses from observed names. Never resolves a catalog selection or reads a target.</summary>
public static class LaunchRanking
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    public static LaunchRecommendation Explain(DiscoveryEntry entry) => Explain(entry, PluginSettings.Current);

    internal static LaunchRecommendation Explain(DiscoveryEntry entry, PluginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var name = DiscoverySignals.ProductStem(entry.Name, settings);
        var product = DiscoverySignals.Normalize(name);
        var words = name.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(DiscoverySignals.Normalize).ToArray();
        var stems = entry.ExecutableHypotheses
            .Where(h => h.Role is ExecutableRole.MainCandidate or ExecutableRole.PossibleProduct &&
                Paths.Equals(Path.GetDirectoryName(h.Path), entry.Path))
            .Select(h => Stem(h.Path)).ToHashSet(StringComparer.Ordinal);
        var rules = settings.LaunchRanking;
        var shortName = words.Length > 1 && words[0].Length >= 4 &&
            HasArchitectureVariant(stems, words[0], settings) ? words[0] : null;
        var client = words.Length > 1 && words[^1].Length >= 4 && rules.InterfaceSuffixes.Contains("CLIENT")
            ? words[^1] + "CLIENT" : null;
        var competingShells = HasCompetingShells(stems, product, settings);
        var evidence = entry.ProductHypotheses.ToDictionary(h => h.EntryPoint, h => h.Evidence, Paths);
        var ranked = Order(entry.ExecutableHypotheses
            .Select(h => h with { Evidence = evidence.GetValueOrDefault(h.Path, h.Evidence) })
            .Select(h => Rank(entry, product, h, shortName, client, competingShells, settings)));
        var leading = ranked.FirstOrDefault();
        var result = Complete(ranked, null);
        if (entry.ExtensionLaunchConflict)
            return result with { Reason = "Extension evidence competes with the executable name. No launch target is supported." };
        var target = result.RecommendedTarget;

        // A service may be the principal process even when a separate UI is recommended.
        // A launcher name alone cannot identify the process behind it.
        var services = ranked.Where(a => a.Context == "Service" &&
            (Stem(a.Path) == product || Stem(a.Path) == product + "SERVICE")).ToArray();
        var principal = services.Length == 1 ? services[0].Path :
            services.Length == 0 && leading is { Context: "Application", Score: >= 300 } ? target : null;
        return result with { PrincipalProcess = principal };
    }

    internal static RankedExecutable[] Order(IEnumerable<RankedExecutable> alternatives) =>
        alternatives.OrderByDescending(a => a.Score).ThenBy(a => a.Path, Paths)
            .ThenBy(a => a.Path, StringComparer.Ordinal).ToArray();

    internal static LaunchRecommendation Complete(RankedExecutable[] ranked, string? principal)
    {
        var leading = ranked.FirstOrDefault();
        var tied = leading is { Score: > 0 } && ranked.Length > 1 && ranked[1].Score == leading.Score;
        var target = !tied && leading is { Score: > 0 } ? leading.Path : null;
        return new(target, principal, tied, tied ? "Equal leading evidence. Path order is for display only." :
            target == null ? "No supported user entry point matches the product." :
            "Unique leading candidate. An explicit selection is still required.", ranked);
    }

    internal static string WithoutArchitecture(string stem, PluginSettings? settings = null)
    {
        var suffix = MatchingSuffix(stem, (settings ?? PluginSettings.Current).LaunchRanking.ArchitectureSuffixes);
        return suffix == null ? stem : stem[..^suffix.Length];
    }

    private static string? MatchingSuffix(string stem, System.Collections.Immutable.ImmutableArray<string> suffixes)
    {
        foreach (var suffix in suffixes)
            if (stem.EndsWith(suffix, StringComparison.Ordinal)) return suffix;
        return null;
    }

    private static bool HasArchitectureVariant(HashSet<string> stems, string name, PluginSettings settings)
    {
        foreach (var stem in stems)
            if (stem.StartsWith(name, StringComparison.Ordinal) &&
                HasSuffixAt(stem, name.Length, settings.LaunchRanking.ArchitectureSuffixes)) return true;
        return false;
    }

    private static bool HasSuffixAt(string stem, int offset, System.Collections.Immutable.ImmutableArray<string> suffixes)
    {
        foreach (var suffix in suffixes)
            if (stem.AsSpan(offset).SequenceEqual(suffix.AsSpan())) return true;
        return false;
    }

    private static bool HasCompetingShells(HashSet<string> stems, string product, PluginSettings settings)
    {
        var count = 0;
        foreach (var suffix in settings.LaunchRanking.ShellSuffixes)
        {
            foreach (var stem in stems)
            {
                if (stem.Length != product.Length + suffix.Length ||
                    !stem.StartsWith(product, StringComparison.Ordinal) ||
                    !stem.EndsWith(suffix, StringComparison.Ordinal)) continue;
                if (++count == 2) return true;
                break;
            }
        }
        return false;
    }

    internal static bool IsSupportStem(string stem, PluginSettings? settings = null) =>
        IsSupportRoleStem(WithoutArchitecture(stem, settings), settings);

    internal static bool IsSupportRoleStem(string roleStem, PluginSettings? settings = null) =>
        MatchingSuffix(roleStem, (settings ?? PluginSettings.Current).LaunchRanking.SupportSuffixes) != null;

    internal static bool StartsWithSupportName(string stem, PluginSettings? settings = null)
    {
        foreach (var suffix in (settings ?? PluginSettings.Current).LaunchRanking.SupportSuffixes)
            if (stem.StartsWith(suffix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Stem(string path) => DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(path));

    private static RankedExecutable Rank(DiscoveryEntry entry, string product, ExecutableHypothesis hypothesis,
        string? shortName, string? client, bool competingShells, PluginSettings settings)
    {
        var path = hypothesis.Path;
        var directory = Path.GetDirectoryName(path);
        var root = Paths.Equals(directory, entry.Path);
        var parent = Path.GetFileName(directory) ?? "";
        var stem = Stem(path);
        RankedExecutable Result(string context, int score, string reason) =>
            new(path, hypothesis.Role, context, score, [.. hypothesis.Evidence, reason]);

        if (hypothesis.Role == ExecutableRole.Maintenance)
            return Result("Maintenance", 0, "Maintenance is excluded from user recommendations.");
        if (hypothesis.NestedArtifact)
            return Result("Unresolved", 0, "Nested package or extension evidence does not establish a host launch target.");
        if (entry.ExtensionLaunchConflict)
            return Result("Unresolved", 0, "Extension evidence competes with the executable name.");
        if (entry.Disposition is DiscoveryDisposition.Package or DiscoveryDisposition.Release ||
            hypothesis.Role == ExecutableRole.ReleaseCandidate)
            return Result("Unresolved", 0, "Release or package identity needs separate evidence.");
        if (product.Length == 0 || !DiscoverySignals.IsApplicationExecutable(path, settings) ||
            DiscoverySignals.IsUnresolvedMaintenanceName(path, entry.Name, settings))
            return Result("Unresolved", 0, "No supported product stem or executable.");
        var serviceProduct = product.StartsWith("SERVICE", StringComparison.Ordinal) ||
            product.EndsWith("SERVICE", StringComparison.Ordinal);
        var rules = settings.LaunchRanking;
        var architecture = MatchingSuffix(stem, rules.ArchitectureSuffixes);
        var roleStem = architecture == null ? stem : stem[..^architecture.Length];
        var launcher = DiscoverySignals.IsLauncher(path, settings);
        if (roleStem.EndsWith("SERVICE", StringComparison.Ordinal) || (serviceProduct && stem == product) ||
            Paths.Equals(parent, "service"))
            return Result("Service", 0, "Possible service process. No evidence of an interactive entry point.");
        if (IsSupportRoleStem(roleStem, settings) ||
            DiscoverySignals.IsAuxiliary(path, settings) && !launcher && stem != product)
            return Result("Support", 0, "Supporting process name. No independent user entry point evidence.");
        if (hypothesis.Role == ExecutableRole.PossibleComponent &&
            !(root && launcher) && !settings.Recognition.InterfaceDirectories.Contains(parent) &&
            !settings.Recognition.BinaryDirectories.Contains(parent) && !DiscoverySignals.IsArchitecture(parent, settings))
            return Result("Component", 0, "Component location lacks launch evidence.");

        var suffix = stem.StartsWith(product, StringComparison.Ordinal) ? stem[product.Length..] : null;
        var roleSuffix = roleStem.StartsWith(product, StringComparison.Ordinal) ? roleStem[product.Length..] : suffix;
        if (roleSuffix != null && rules.UtilitySuffixes.Contains(roleSuffix))
            return Result("Utility", 0, "Separate tool or server hypothesis. Explicit selection is possible.");
        if (serviceProduct && (suffix == null || !rules.InterfaceSuffixes.Contains(suffix)))
            return Result("Component", 0, "Service product without explicit UI evidence.");
        if (suffix != null && rules.ShellSuffixes.Contains(suffix))
            return competingShells ? Result("Shell", 300, "Competing shell entry points require explicit selection.") :
                Result("Utility", 0, "Shell utility without independent UI evidence.");

        // Name bands do not overlap. Root support breaks ties only within a name score.
        var context = launcher ? "Launcher" :
            suffix != null && rules.InterfaceSuffixes.Contains(suffix) || stem == client ||
            settings.Recognition.InterfaceDirectories.Contains(parent) ? "UI" : "Application";
        RankedExecutable Match(int score, string reason) => Result(context, score + (root ? 1 : 0),
            reason + (root ? " Direct product folder (+1)." : " Nested alternative."));
        if (stem == product) return Match(300, "Exact normalized product stem.");
        if (suffix != null && rules.LauncherSuffixes.Contains(suffix)) return Match(200, "Product stem with launcher suffix.");
        if (suffix != null && rules.ArchitectureSuffixes.Contains(suffix))
            return Match(200, "Product stem with architecture suffix.");
        if (suffix != null && rules.InterfaceSuffixes.Contains(suffix))
            return Match(200, "Product stem with user interface suffix.");
        if (stem == client) return Match(190, "Client matches the final product word.");
        if (stem == shortName) return Match(190, "First product word corroborated by architecture variant.");
        if (shortName != null && stem.StartsWith(shortName, StringComparison.Ordinal) &&
            HasSuffixAt(stem, shortName.Length, rules.ArchitectureSuffixes))
            return Match(180, "First product word with architecture suffix.");

        // Compare edition-bearing names in either direction without an edition dictionary.
        var shorter = Math.Min(stem.Length, product.Length);
        var longer = Math.Max(stem.Length, product.Length);
        if (shorter >= 3 && shorter * 5 >= longer * 2 && (suffix != null || product.StartsWith(stem, StringComparison.Ordinal)))
            return Match(100 + 2 * (shorter * 39 / longer), $"Shared product prefix ({shorter}/{longer} characters).");
        return Result("Unresolved", 0, "Insufficient product name similarity.");
    }
}

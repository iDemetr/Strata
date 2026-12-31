using CORE.Plugins.Configuration;

namespace CORE.Library;

// Only eligible observations may supply peers. Directory-qualified keys keep
// a support tool in another folder from completing a pair.
internal sealed class MaintenanceEvidence
{
    private readonly PluginSettings settings;
    private readonly Dictionary<string, string> pairs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> peers;

    internal MaintenanceEvidence(string[] paths, PluginSettings settings)
    {
        this.settings = settings;
        var names = paths.Select(NameKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
            if (DiscoverySignals.MaintenancePairProduct(path, names, settings) is { } product)
                pairs[path] = product;
        peers = paths.Where(path => !IsPaired(path) && !RemovalName(path) &&
                DiscoverySignals.IsApplicationExecutable(path, settings) && !DiscoverySignals.IsAuxiliary(path, settings))
            .Select(NameKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string NameKey(string path) => Path.Combine(Path.GetDirectoryName(path)!,
        DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(path)));

    private bool RemovalName(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        return settings.ExecutablePatterns.UninstallerPrefix.IsMatch(stem) ||
            DiscoverySignals.NamedUninstallerPeer(stem, settings) != null;
    }

    internal bool IsPaired(string path) => pairs.ContainsKey(path);

    internal bool IsMaintenance(string path) =>
        IsPaired(path) || DiscoverySignals.IsMaintenance(path, peers, settings);

    internal bool SuggestsInstallation(string[] local, IEnumerable<string> launch) =>
        local.Any(path => IsMaintenance(path) && (DiscoverySignals.IsUninstaller(path, settings) ||
            !IsPaired(path) && RemovalName(path))) ||
        pairs.Count > 0 && pairs.Values.Intersect(launch.Select(NameKey), StringComparer.OrdinalIgnoreCase).Any();
}

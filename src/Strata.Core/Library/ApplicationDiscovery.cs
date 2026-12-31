using System.Text;
using System.Text.RegularExpressions;
using CORE.Modules;
using CORE.Plugins.Configuration;

namespace CORE.Library;

public enum DiscoveryStatus { Installed, FolderRunnable, InsufficientEvidence }
public sealed record DiscoveryIssue(string Path, string Reason);

public sealed record DiscoveryComponent(string Path, TypeEntity Kind, string[] Evidence);
public enum DiscoveryDisposition { Product, Component, Release, Package, Unknown, PossibleCollection }
public enum DiscoveryUncertainty { None, InsufficientEvidence, CompetingRoles, MultipleLaunchTargets }
public enum ExecutableRole { MainCandidate, PossibleProduct, PossibleComponent, Maintenance, ReleaseCandidate }
public sealed record ExecutableHypothesis(string Path, ExecutableRole Role, string Group, string[] Evidence)
{
    internal bool NestedArtifact { get; init; }
}
public sealed record ProductHypothesis(string EntryPoint, ExecutableRole Role, string[] Evidence);
public sealed record DiscoveryEntry(string Path, string Name, TypeEntity Type, DiscoveryStatus Status,
    string? MainExecutable, DiscoveryComponent[] Components, string[] Evidence, bool Ambiguous)
{
    public DiscoveryDisposition Disposition { get; init; }
    public DiscoveryUncertainty Uncertainty { get; init; }
    public string[] LaunchCandidates { get; init; } = [];
    public string[] ReleasePaths { get; init; } = [];
    public ExecutableHypothesis[] ExecutableHypotheses { get; init; } = [];
    public ProductHypothesis[] ProductHypotheses { get; init; } = [];
    internal bool ExtensionLaunchConflict { get; init; }
}

internal interface IDiscoverySearch
{
    DiscoveryEntry[] Search(IReadOnlyList<DiscoveryEntry> entries, string query);
}

public sealed class DiscoveryResult
{
    private readonly IDiscoverySearch search;
    public AppLibrary Library { get; }
    public IReadOnlyList<DiscoveryEntry> Entries { get; }
    public IReadOnlyList<DiscoveryIssue> Issues { get; }
    public bool IsComplete => Issues.Count == 0;
    public IReadOnlyList<DiscoveredArtifact> Artifacts { get; }

    internal DiscoveryResult(AppLibrary library, DiscoveryEntry[] entries, IDiscoverySearch search, DiscoveryIssue[] issues, DiscoveredArtifact[] artifacts)
    {
        Library = library;
        Entries = Array.AsReadOnly(entries);
        this.search = search;
        Issues = Array.AsReadOnly(issues);
        Artifacts = Array.AsReadOnly(artifacts);
    }

    public DiscoveryEntry[] Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return search.Search(Entries, query);
    }
}

/// <summary>Discovers products from bounded collection observations, without executing files.</summary>
public static class ApplicationDiscovery
{
    // Preserve the original single-root API for existing clients.
    public static AppLibrary Discover(string root) => Discover(new[] { root }).Library;

    public static DiscoveryResult Discover(IEnumerable<string> roots, ModuleRegistry? modules = null) =>
                CreateDiscovery(roots, modules ?? ModuleRegistry.CreateBundled());

    private static DiscoveryResult CreateDiscovery(IEnumerable<string> roots, ModuleRegistry modules) =>
        Discover(roots, modules, new ModuleDiscoverySearch(modules));

    // Browse may return partial results. Issues identify every skipped path.
    // Discover remains strict and is the appropriate API for snapshots.
    public static DiscoveryResult Browse(IEnumerable<string> roots, ModuleRegistry? modules = null)
    {
        modules ??= ModuleRegistry.CreateBundled();
        return Discover(roots, modules, new ModuleDiscoverySearch(modules), bestEffort: true);
    }
    internal static DiscoveryResult Discover(IEnumerable<string> roots, ModuleRegistry modules, IDiscoverySearch search, bool bestEffort = false)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(search);
        var paths = roots.Select(root =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0) throw new ArgumentException("Select at least one collection root.", nameof(roots));
        var issues = bestEffort ? new List<DiscoveryIssue>() : null;
        var available = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(path); }
                catch (FileNotFoundException ex)
                {
                    throw new DirectoryNotFoundException($"Collection not found: {path}", ex);
                }
                if ((attributes & FileAttributes.Directory) == 0)
                    throw new DirectoryNotFoundException($"Collection is not a directory: {path}");
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Collection root is a reparse point: {path}");
                available.Add(path);
            }
            catch (Exception ex) when (issues != null && ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(path, ex.Message));
            }
        }

        // Materialize the complete scan before returning anything to history or clients.
        var candidates = modules.EnumerateCandidates(available, issues);
        var entries = candidates.Select(candidate => Recognize(candidate, modules.Settings))
            .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var library = new AppLibrary();
        foreach (var entry in entries.Where(e => e.Status != DiscoveryStatus.InsufficientEvidence))
        {
            var product = new Product(entry.Name, entry.Type, entry.Path);
            foreach (var component in entry.Components)
                product.Components.Add(new ProductComponent(product, Path.GetFileName(component.Path), component.Path, component.Kind));
            library.Append(entry.Path, product);
        }
        var artifacts = bestEffort ? modules.FindArtifacts(available, candidates, issues) : [];
        return new(library, entries, search, issues?.DistinctBy(issue => issue.Path, StringComparer.OrdinalIgnoreCase).ToArray() ?? [], artifacts);
    }

    internal static DiscoveryEntry Recognize(CandidateFolder folder) => Recognize(folder, PluginSettings.Current);

    internal static DiscoveryEntry Recognize(CandidateFolder folder, PluginSettings settings)
    {
        var nestedArtifacts = DiscoverySignals.NestedArtifactDirectories(folder.Path, folder.Files, settings);
        bool InNestedArtifact(CandidateFile file) => nestedArtifacts != null &&
            nestedArtifacts.Contains(Path.GetDirectoryName(file.Path)!);
        if (nestedArtifacts != null)
            folder = folder with { Files = folder.Files.Select(f => InNestedArtifact(f) && f.LaunchLocation
                ? f with { LaunchLocation = false } : f).ToArray() };
        var name = new DirectoryInfo(folder.Path).Name;
        var executables = folder.Files.Where(f => Path.GetExtension(f.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        static string NameKey(CandidateFile f) => Path.Combine(Path.GetDirectoryName(f.Path)!,
            DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(f.Path)));
        var local = executables.Where(e => e.LaunchLocation).ToArray();
        var allNames = local.Select(NameKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in local)
            if (DiscoverySignals.MaintenancePairProduct(file.Path, allNames, settings) is { } product)
                pairs[file.Path] = product;
        bool RemovalName(CandidateFile f)
        {
            var stem = Path.GetFileNameWithoutExtension(f.Path);
            return settings.ExecutablePatterns.UninstallerPrefix.IsMatch(stem) ||
                DiscoverySignals.NamedUninstallerPeer(stem, settings) != null;
        }
        var peerNames = local.Where(e => !pairs.ContainsKey(e.Path) && !RemovalName(e) &&
                DiscoverySignals.IsApplicationExecutable(e.Path, settings) && !DiscoverySignals.IsAuxiliary(e.Path, settings))
            .Select(NameKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Maintenance(CandidateFile f) => pairs.ContainsKey(f.Path) || DiscoverySignals.IsMaintenance(f.Path, peerNames, settings);
        bool UnresolvedName(CandidateFile f) => DiscoverySignals.IsUnresolvedMaintenanceName(f.Path, name, settings);
        var launch = executables.Where(f => f.LaunchLocation && !Maintenance(f) &&
            !UnresolvedName(f) && DiscoverySignals.IsApplicationExecutable(f.Path, settings)).ToArray();
        var matching = launch.Where(f => DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(f.Path)) ==
            DiscoverySignals.Normalize(DiscoverySignals.ProductStem(name, settings))).ToArray();
        // A matching stem does not erase other possible applications in the same folder.
        // A launcher can itself be the user-facing product. Keep this weak
        // hypothesis only for a single direct launcher without another main.
        var directLaunchers = launch.Where(f => DiscoverySignals.IsLauncher(f.Path, settings) &&
            StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(f.Path), folder.Path)).ToArray();
        var standaloneLauncher = folder.Depth == 1 && !folder.ParentHasExecutable &&
            directLaunchers.Length == 1 && !launch.Any(f => !directLaunchers.Contains(f) &&
                !DiscoverySignals.IsAuxiliary(f.Path, settings)) ? directLaunchers[0] : null;
        var viable = launch.Where(f => matching.Contains(f) || !DiscoverySignals.IsAuxiliary(f.Path, settings) ||
            f == standaloneLauncher).ToArray();
        var main = viable.Length == 1 ? viable[0] : null;
        var ambiguous = viable.Length > 1;
        var hypotheses = executables.Select(f =>
        {
            var stem = DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(f.Path));
            var isMatch = matching.Contains(f);
            var role = Maintenance(f) ? ExecutableRole.Maintenance :
                !f.LaunchLocation || UnresolvedName(f) || !DiscoverySignals.IsApplicationExecutable(f.Path, settings) ||
                DiscoverySignals.IsAuxiliary(f.Path, settings) && !isMatch && f != standaloneLauncher ? ExecutableRole.PossibleComponent :
                f.ReleasePath != null ? ExecutableRole.ReleaseCandidate :
                isMatch ? ExecutableRole.MainCandidate : ExecutableRole.PossibleProduct;
            var reason = role switch
            {
                ExecutableRole.Maintenance => "Maintenance filename pattern.",
                _ when InNestedArtifact(f) => "Executable belongs to a nested package or extension directory; host ownership is unverified.",
                ExecutableRole.PossibleComponent => "Support location or auxiliary filename pattern; ownership is unverified.",
                ExecutableRole.ReleaseCandidate => "Executable in a version-shaped directory.",
                ExecutableRole.MainCandidate => "Executable stem matches the folder name.",
                _ => "Executable in a supported launch location; product identity is unresolved."
            };
            return new ExecutableHypothesis(f.Path, role, stem, pairs.ContainsKey(f.Path)
                ? [reason, "Matching setup and removal executables in the same folder support maintenance classification."]
                : [reason]) { NestedArtifact = InNestedArtifact(f) };
        }).ToArray();
        var localFiles = folder.Files.Where(f => f.ReleasePath == null)
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var productHypotheses = hypotheses.Select(h =>
        {
            var sidecars = DiscoverySignals.ManagedSidecars(h.Path, localFiles);
            var role = h.Role == ExecutableRole.MainCandidate ? ExecutableRole.PossibleProduct : h.Role;
            var reasons = h.Evidence.ToList();
            if (DiscoverySignals.HasManagedBundle(h.Path, localFiles))
                reasons.Add(DiscoverySignals.IsManagedProductCandidate(h.Path, folder.Path, localFiles, settings)
                    ? "Matching managed assembly and runtime configuration corroborate this entry point; ownership is unverified."
                    : "Matching managed assembly and runtime configuration were found, but folder identity or technical context does not support product promotion.");
            if (DiscoverySignals.IsTechnicalContext(Path.GetDirectoryName(h.Path) ?? folder.Path, settings))
                reasons.Add("Technical directory context may describe a component or shared tool.");
            foreach (var sidecar in sidecars)
                reasons.Add("Adjacent matching sidecar: " + sidecar);
            if (localFiles.TryGetValue(h.Path + ".manifest", out var manifest))
                reasons.Add("Adjacent executable manifest: " + manifest.Path);
            return new ProductHypothesis(h.Path, role, reasons.ToArray());
        }).ToArray();
        var installed = local.Any(f => Maintenance(f) && (DiscoverySignals.IsUninstaller(f.Path, settings) ||
            !pairs.ContainsKey(f.Path) && RemovalName(f)));
        if (!installed && pairs.Count > 0)
            installed = pairs.Values.Intersect(launch.Select(NameKey), StringComparer.OrdinalIgnoreCase).Any();
        var game = folder.Files.Any(f => f.LaunchLocation && DiscoverySignals.IsGameMarker(f.Path, settings));
        var package = DiscoverySignals.HasPackage(folder.Path, folder.Files, settings);
        var releases = folder.Files.Where(f => f.ReleasePath != null).Select(f => f.ReleasePath!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var components = executables.Where(f => !f.LaunchLocation || DiscoverySignals.IsUpdater(f.Path, settings))
            .Select(f => new DiscoveryComponent(f.Path,
                DiscoverySignals.IsUpdater(f.Path, settings) ? TypeEntity.Updater : TypeEntity.Component,
                ["Possible support component within the product folder; ownership is unverified."])).ToArray();
        var evidence = new List<string>();
        foreach (var api in folder.Files.Where(f => f.LaunchLocation && DiscoverySignals.IsPlatformApi(f.Path, settings)))
            evidence.Add("Distribution platform API observed without establishing game identity: " + api.Path);
        var candidates = viable.Select(f => f.Path).ToArray();

        DiscoveryEntry Unresolved(DiscoveryDisposition disposition, string reason, bool uncertain)
        {
            evidence.Add(reason);
            var uncertainty = ambiguous ? DiscoveryUncertainty.MultipleLaunchTargets :
                disposition == DiscoveryDisposition.Component ? DiscoveryUncertainty.CompetingRoles :
                uncertain ? DiscoveryUncertainty.InsufficientEvidence : DiscoveryUncertainty.None;
            return new(folder.Path, name, TypeEntity.Unknow, DiscoveryStatus.InsufficientEvidence,
                null, components, evidence.ToArray(), ambiguous)
            {
                Disposition = disposition, Uncertainty = uncertainty, LaunchCandidates = candidates,
                ReleasePaths = releases, ExecutableHypotheses = hypotheses, ProductHypotheses = productHypotheses
            };
        }

        if (package)
            return Unresolved(DiscoveryDisposition.Package,
                "Package manifests are present. Package identity and its application or modules require separate evidence.", true);
        if (DiscoverySignals.IsVersion(name, settings))
            return Unresolved(DiscoveryDisposition.Release, "Version-shaped directory may be a release, not a separate product.", true);

        // A nested matching filename can be an independent product or a component.
        // Names alone cannot resolve that distinction.
        var managed = viable.Where(f => DiscoverySignals.IsManagedProductCandidate(f.Path, folder.Path, localFiles, settings)).ToArray();
        if (viable.Length > 0 && !game && !installed && managed.Length == 0 &&
            DiscoverySignals.HasExtension(folder.Path, folder.Files, settings))
            return Unresolved(DiscoveryDisposition.Unknown,
                "Extension manifest and companion files support an extension role. Executable names alone cannot resolve a product launch target.", true)
                with { Uncertainty = DiscoveryUncertainty.CompetingRoles, ExtensionLaunchConflict = true };
        if (!game && !installed && managed.Length == 0 && main != null &&
            DiscoverySignals.HasManagedBundle(main.Path, localFiles))
            return Unresolved(DiscoveryDisposition.Unknown,
                "Managed sidecars lack a matching folder name or occur in a technical context. The entry point may be a component.", true);
        var independent = (game || installed || managed.Length > 0) && viable.Length > 0;
        var coherentRelease = matching.Length > 0 && matching.All(f => f.ReleasePath != null);
        if (!independent && standaloneLauncher == null && viable.Length > 0 && viable.All(f => DiscoverySignals.IsAuxiliary(f.Path, settings)))
            return Unresolved(DiscoveryDisposition.Component,
                "Only auxiliary executable names were found. A standalone product is unconfirmed.", true);
        var distinctTargets = viable.Select(f => DiscoverySignals.Normalize(Path.GetFileNameWithoutExtension(f.Path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (folder.Depth > 1 && distinctTargets > 1)
            return Unresolved(DiscoveryDisposition.PossibleCollection,
                "Distinct executable stems may represent independent products or components. A single product identity is unconfirmed.", true);
        var portableRoot = name.EndsWith("portable", StringComparison.OrdinalIgnoreCase) && matching.Length == 1 &&
            StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(matching[0].Path), folder.Path) &&
            executables.Any(f => !f.LaunchLocation && !InNestedArtifact(f) &&
                StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(f.Path), Path.GetFileName(matching[0].Path)) &&
                DiscoverySignals.IsArchitecture(Path.GetFileName(Path.GetDirectoryName(f.Path)!), settings));
        var nestedNameOnly = folder.Depth > 1 && !independent && !coherentRelease && !portableRoot;
        if (folder.ParentHasExecutable && !portableRoot && !(independent && (matching.Length > 0 || managed.Length > 0)))
            return Unresolved(DiscoveryDisposition.Unknown,
                "An ancestor also contains an executable. Independent product and component ownership remain competing hypotheses.", true)
                with { Uncertainty = DiscoveryUncertainty.CompetingRoles };
        if (nestedNameOnly)
            return Unresolved(DiscoveryDisposition.Unknown,
                "A nested executable may be a product or a component. Filename evidence alone cannot resolve it.", true);
        if (main == null && !ambiguous)
            return Unresolved(DiscoveryDisposition.Unknown,
                "No application executable found in a supported launch location.", false);
        if (ambiguous && !(independent || matching.Length > 0))
            return Unresolved(DiscoveryDisposition.Unknown,
                "Multiple possible executables; no unique main executable or independent product marker.", true);

        if (main != null) evidence.Add($"Executable: {main.Path}");
        else evidence.Add("Multiple possible executables; no unique main executable was selected.");
        if (matching.Length > 0) evidence.Add("Executable name matches the product folder.");
        else if (main != null) evidence.Add("Only one non-maintenance application executable was found.");
        if (releases.Length > 0) evidence.Add("Version-shaped directories are possible releases of this product.");
        if (standaloneLauncher != null)
            evidence.Add("A direct launcher has no other primary executable in this folder. Standalone use is a weak hypothesis.");
        if (game) evidence.Add("Game runtime marker found.");
        if (managed.Length > 0) evidence.Add("Managed entry point sidecars found; product ownership is unverified.");
        evidence.Add(installed ? "Uninstaller present; installation is inferred, not verified." :
            "Folder-runnable candidate; installation was not verified.");
        return new(folder.Path, name, game ? TypeEntity.Game : TypeEntity.Application,
            installed ? DiscoveryStatus.Installed : DiscoveryStatus.FolderRunnable,
            main?.Path, components, evidence.ToArray(), ambiguous)
        {
            Disposition = DiscoveryDisposition.Product, Uncertainty = ambiguous ? DiscoveryUncertainty.MultipleLaunchTargets : DiscoveryUncertainty.None,
            LaunchCandidates = candidates, ReleasePaths = releases, ExecutableHypotheses = hypotheses,
            ProductHypotheses = productHypotheses
        };
    }
}

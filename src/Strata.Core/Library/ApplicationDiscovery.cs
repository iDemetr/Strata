using System.Text;
using System.Text.RegularExpressions;
using CORE.Modules;

namespace CORE.Library;

public enum DiscoveryStatus { Installed, FolderRunnable, InsufficientEvidence }
public sealed record DiscoveryIssue(string Path, string Reason);

public sealed record DiscoveryComponent(string Path, TypeEntity Kind, string[] Evidence);
public sealed record DiscoveryEntry(string Path, string Name, TypeEntity Type, DiscoveryStatus Status,
    string? MainExecutable, DiscoveryComponent[] Components, string[] Evidence, bool Ambiguous);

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
    private static readonly Regex Utility = new(
        @"(?:setup|unins(?:tall(?:er)?)?\d*|uninstall\d*|install(?:er)?|updat(?:e|er)|patcher|crashreporter|crashhandler)(?:[._ 0-9-]*(?:x86|x64|arm64)?\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Updater = new(
        @"(?:updat(?:e|er)|patcher)(?:[._ 0-9-]*(?:x86|x64|arm64)?\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Uninstaller = new(
        @"^unins(?:tall(?:er)?)?\d*\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly HashSet<string> GameMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam_api.dll", "steam_api64.dll", "UnityPlayer.dll", "GameAssembly.dll",
        "EOSSDK-Win32-Shipping.dll", "EOSSDK-Win64-Shipping.dll"
    };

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
        var entries = candidates.Select(Recognize).OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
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

    private static DiscoveryEntry Recognize(CandidateFolder folder)
    {
        var name = new DirectoryInfo(folder.Path).Name;
        var executables = folder.Files.Where(f => string.Equals(Path.GetExtension(f.Path), ".exe", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var launch = executables.Where(f => f.LaunchLocation && !Utility.IsMatch(Path.GetFileName(f.Path))).ToArray();
        var matching = launch.Where(f => Normalize(Path.GetFileNameWithoutExtension(f.Path)) == Normalize(name)).ToArray();
        var main = matching.Length == 1 ? matching[0] : matching.Length == 0 && launch.Length == 1 ? launch[0] : null;
        var ambiguous = main == null && launch.Length > 1 || matching.Length > 1;
        var components = executables.Where(f => Updater.IsMatch(Path.GetFileName(f.Path)))
            .Select(f => new DiscoveryComponent(f.Path, TypeEntity.Updater, ["Updater executable within product folder."])).ToArray();
        var evidence = new List<string>();
        var installed = executables.Any(f => f.LaunchLocation && Uninstaller.IsMatch(Path.GetFileName(f.Path)));
        var game = folder.Files.Any(f => f.LaunchLocation &&
            (GameMarkers.Contains(Path.GetFileName(f.Path)) ||
             Regex.IsMatch(Path.GetFileName(f.Path), @"-Win(?:32|64)-Shipping\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
        if (main == null)
        {
            evidence.Add(ambiguous ? "Multiple possible executables; no unique main executable." : "No application executable found in a supported launch location.");
            if (ambiguous && (game || installed))
            {
                if (game) evidence.Add("Game runtime marker found.");
                if (installed) evidence.Add("Uninstaller present; installation is inferred, not verified.");
                return new(folder.Path, name, game ? TypeEntity.Game : TypeEntity.Application,
                    installed ? DiscoveryStatus.Installed : DiscoveryStatus.FolderRunnable,
                    null, components, evidence.ToArray(), true);
            }
            return new(folder.Path, name, TypeEntity.Unknow, DiscoveryStatus.InsufficientEvidence, null, components, evidence.ToArray(), ambiguous);
        }
        evidence.Add($"Executable: {main.Path}");
        evidence.Add(matching.Length == 1 ? "Executable name matches the product folder." : "Only one non-maintenance executable was found.");
        if (game) evidence.Add("Game runtime marker found.");
        evidence.Add(installed ? "Uninstaller present; installation is inferred, not verified." :
            "Folder-runnable candidate; installation was not verified.");
        return new(folder.Path, name, game ? TypeEntity.Game : TypeEntity.Application,
            installed ? DiscoveryStatus.Installed : DiscoveryStatus.FolderRunnable, main.Path, components, evidence.ToArray(), ambiguous);
    }

    private static string Normalize(string value) =>
        new string(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
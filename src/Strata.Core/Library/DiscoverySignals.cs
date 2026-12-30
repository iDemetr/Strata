using System.Text.RegularExpressions;

namespace CORE.Library;

internal static class DiscoverySignals
{
    private static readonly Regex Utility = new(
        @"(?:setup|unins(?:tall(?:er)?)?\d*|uninstall\d*|install(?:er)?|updat(?:e|er)|patcher|crashreporter|crashhandler)(?:[._ 0-9-]*(?:x86|x64|arm64)?\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Uninstaller = new(@"^unins(?:tall(?:er)?)?\d*\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Version = new(@"^v?\d+(?:[._-]\d+){1,4}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Shipping = new(@"-Win(?:32|64)-Shipping\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly HashSet<string> GameMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam_api.dll", "steam_api64.dll", "UnityPlayer.dll", "GameAssembly.dll",
        "EOSSDK-Win32-Shipping.dll", "EOSSDK-Win64-Shipping.dll"
    };

    private static readonly Regex Updater = new(@"(?:updat(?:e|er)|patcher)(?:[._ 0-9-]*(?:x86|x64|arm64)?\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex Auxiliary = new(@"(?:helper|service|runtime|launcher|plugin|driver|.+host)(?:[._ 0-9-]*\.exe)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    internal static bool IsLauncher(string path) => Path.GetFileName(path).EndsWith("launcher.exe", StringComparison.OrdinalIgnoreCase);
    internal static bool IsUpdater(string path) => Updater.IsMatch(Path.GetFileName(path));
    internal static bool IsAuxiliary(string path) => Auxiliary.IsMatch(Path.GetFileName(path));
    internal static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    internal static bool IsArchitecture(string name) =>
        name.Equals("x64", StringComparison.OrdinalIgnoreCase) || name.Equals("x86", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("arm64", StringComparison.OrdinalIgnoreCase);
    internal static bool IsVersion(string name) => Version.IsMatch(name);
    internal static bool IsApplicationExecutable(string path) =>
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !Utility.IsMatch(Path.GetFileName(path));
    internal static bool IsUninstaller(string path) => Uninstaller.IsMatch(Path.GetFileName(path));
    internal static bool IsGameMarker(string path) => GameMarkers.Contains(Path.GetFileName(path)) ||
        Shipping.IsMatch(Path.GetFileName(path));
    internal static bool HasPackage(IEnumerable<CandidateFile> files)
    {
        var names = files.Where(f => f.ReleasePath == null).Select(f => Path.GetFileName(f.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Contains("AppxManifest.xml") && names.Contains("AppxBlockMap.xml");
    }

    // Managed application sidecars corroborate an entry point without proving product ownership.
    internal static string[] ManagedSidecars(string executable, IReadOnlyDictionary<string, CandidateFile> files)
    {
        return new[] { ".dll", ".deps.json", ".runtimeconfig.json" }
            .Select(extension => Path.ChangeExtension(executable, extension))
            .Where(path => files.ContainsKey(path)).Select(path => files[path].Path).ToArray();
    }

    internal static bool HasManagedBundle(string executable, IReadOnlyDictionary<string, CandidateFile> files)
    {
        var sidecars = ManagedSidecars(executable, files).Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stem = Path.GetFileNameWithoutExtension(executable);
        return sidecars.Contains(stem + ".dll") && sidecars.Contains(stem + ".runtimeconfig.json");
    }

    private static readonly HashSet<string> TechnicalDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "sdk", "sdks", "sdktools", "module", "modules", "asset", "assets", "shared", "sharedtools", "nodemodules",
        "mod", "mods", "plugin", "plugins", "extension", "extensions", "tools", "tooling",
        "dependencies", "vendor", "packages", "runtimes", "redist", "resources"
    };

    internal static bool IsTechnicalContext(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => TechnicalDirectories.Contains(Normalize(segment)));

    internal static bool ManagedMatchesFolder(string executable, string folder) =>
        StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileNameWithoutExtension(executable), Path.GetFileName(folder));

    internal static bool IsManagedProductCandidate(string executable, string folder,
        IReadOnlyDictionary<string, CandidateFile> files) =>
        !IsTechnicalContext(Path.GetDirectoryName(executable) ?? folder) && !IsTechnicalContext(folder) &&
        ManagedMatchesFolder(executable, folder) && !IsAuxiliary(executable) && !IsUpdater(executable) &&
        HasManagedBundle(executable, files);
    internal static bool HasAnchor(string name, IEnumerable<CandidateFile> files)
    {
        var list = files.Where(f => f.LaunchLocation).ToArray();
        return list.Any(f => IsUninstaller(f.Path) || IsGameMarker(f.Path) ||
            IsApplicationExecutable(f.Path) && Normalize(Path.GetFileNameWithoutExtension(f.Path)) == Normalize(name));
    }
}

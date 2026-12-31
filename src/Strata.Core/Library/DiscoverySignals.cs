using CORE.Plugins.Configuration;

namespace CORE.Library;

internal static class DiscoverySignals
{
    internal static bool IsLauncher(string path, PluginSettings settings)
    {
        if (!Path.GetExtension(path.AsSpan()).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        var stem = Path.GetFileNameWithoutExtension(path.AsSpan());
        // Match Normalize without allocating a new stem for every auxiliary check.
        foreach (var suffix in settings.LaunchRanking.LauncherSuffixes)
        {
            var remaining = suffix.Length;
            for (var i = stem.Length - 1; i >= 0; i--)
            {
                if (!char.IsLetterOrDigit(stem[i])) continue;
                if (char.ToUpperInvariant(stem[i]) != suffix[--remaining]) break;
                if (remaining == 0) return true;
            }
        }
        return false;
    }
    internal static bool IsUpdater(string path, PluginSettings? settings = null) => (settings ?? PluginSettings.Current).ExecutablePatterns.Updater.IsMatch(Path.GetFileName(path));
    internal static bool IsAuxiliary(string path, PluginSettings? settings = null)
    {
        settings ??= PluginSettings.Current;
        return settings.ExecutablePatterns.Auxiliary.IsMatch(Path.GetFileName(path)) || IsLauncher(path, settings);
    }
    internal static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    internal static bool IsArchitecture(string name, PluginSettings? settings = null) =>
        (settings ?? PluginSettings.Current).Recognition.Architectures.Contains(name);
    internal static bool IsVersion(string name, PluginSettings? settings = null) => (settings ?? PluginSettings.Current).ExecutablePatterns.Version.IsMatch(name);
    internal static bool IsApplicationExecutable(string path, PluginSettings? settings = null)
    {
        var patterns = (settings ?? PluginSettings.Current).ExecutablePatterns;
        if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        var file = Path.GetFileName(path);
        var stem = Path.GetFileNameWithoutExtension(file);
        return !patterns.BareUninstall.IsMatch(stem) && !patterns.Uninstaller.IsMatch(file) &&
            (!patterns.Utility.IsMatch(file) || EmbeddedProductName(stem, patterns));
    }
    private static bool EmbeddedProductName(string stem, ExecutablePatternSettings patterns) =>
        patterns.EmbeddedUninstall.IsMatch(stem) && !patterns.SeparatedUninstall.IsMatch(stem);
    internal static string ProductStem(string folderName, PluginSettings settings)
    {
        var product = folderName;
        var separator = folderName.AsSpan().LastIndexOfAny("._ -");
        if (separator >= 0 && settings.Recognition.ProductFolderSuffixes.Contains(folderName[(separator + 1)..]))
            product = folderName.AsSpan(0, separator).TrimEnd("._ -").ToString();
        var version = settings.ExecutablePatterns.ProductVersionSuffix.Match(product);
        return version.Success && version.Index + version.Length == product.Length
            ? product[..version.Index] : product;
    }
    internal static bool IsUninstaller(string path, PluginSettings? settings = null) => (settings ?? PluginSettings.Current).ExecutablePatterns.Uninstaller.IsMatch(Path.GetFileName(path));
    internal static string? NamedUninstallerPeer(string stem, PluginSettings settings)
    {
        foreach (var pair in settings.MaintenancePairs)
            if (stem.Length > pair.Uninstall.Length && stem[pair.Uninstall.Length] == ' ' &&
                stem.StartsWith(pair.Uninstall, StringComparison.OrdinalIgnoreCase))
                return Normalize(stem[(pair.Uninstall.Length + 1)..]);
        return null;
    }

    // The returned key includes the directory. Only a matching application in
    // that same directory can turn a tool pair into an installation hint.
    internal static string? MaintenancePairProduct(string path, IReadOnlySet<string> allNames, PluginSettings settings)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        string? Match(string suffix, string partner)
        {
            if (!stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;
            var product = Normalize(stem[..^suffix.Length]);
            if (product.Length == 0) return null;
            var key = Path.Combine(Path.GetDirectoryName(path)!, product);
            return allNames.Contains(key + Normalize(partner)) ? key : null;
        }
        foreach (var pair in settings.MaintenancePairs)
            if ((Match(pair.Uninstall, pair.Setup) ?? Match(pair.Setup, pair.Uninstall)) is { } key) return key;
        return null;
    }

    internal static bool IsMaintenance(string path, IReadOnlySet<string> peers, PluginSettings settings)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var patterns = settings.ExecutablePatterns;
        if (IsUninstaller(path, settings) || patterns.BareUninstall.IsMatch(stem)) return true;
        if (NamedUninstallerPeer(stem, settings) is { } peer)
            return peer.Length > 0 && peers.Contains(Path.Combine(Path.GetDirectoryName(path)!, peer));
        return patterns.Utility.IsMatch(Path.GetFileName(path)) && !EmbeddedProductName(stem, patterns);
    }
    internal static bool IsUnresolvedMaintenanceName(string path, string folderName, PluginSettings settings) =>
        NamedUninstallerPeer(Path.GetFileNameWithoutExtension(path), settings) != null &&
        Normalize(Path.GetFileNameWithoutExtension(path)) != Normalize(ProductStem(folderName, settings));
    internal static bool IsPlatformApi(string path, PluginSettings? settings = null) =>
        (settings ?? PluginSettings.Current).Recognition.PlatformApis.GetAlternateLookup<ReadOnlySpan<char>>()
            .Contains(Path.GetFileName(path.AsSpan()));
    internal static bool IsGameMarker(string path, PluginSettings? settings = null)
    {
        settings ??= PluginSettings.Current;
        var name = Path.GetFileName(path.AsSpan());
        return settings.Recognition.GameMarkers.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name) ||
            settings.ExecutablePatterns.Shipping.IsMatch(name);
    }
    internal static bool IsPackageMarker(string path, PluginSettings? settings = null) =>
        Path.GetFileName(path.AsSpan()).Equals((settings ?? PluginSettings.Current).Artifacts.PackageFiles[0].AsSpan(),
            StringComparison.OrdinalIgnoreCase);
    private static bool IsExtensionCompanion(ReadOnlySpan<char> name, PluginSettings settings) =>
        !name.Equals(settings.Artifacts.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase) &&
        (name.Equals(settings.Artifacts.ExtensionContentTypes.AsSpan(), StringComparison.OrdinalIgnoreCase) ||
         Path.GetExtension(name).Equals(settings.Artifacts.AssemblyExtension.AsSpan(), StringComparison.OrdinalIgnoreCase));

    // Non-launch locations still contribute artifact names used to detect nested packages and extensions.
    internal static bool IsNonLaunchEvidence(string path, PluginSettings? settings = null)
    {
        settings ??= PluginSettings.Current;
        var name = Path.GetFileName(path.AsSpan());
        if (Path.GetExtension(name).Equals(".exe".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            name.Equals(settings.Artifacts.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase) ||
            IsExtensionCompanion(name, settings)) return true;
        foreach (var file in settings.Artifacts.PackageFiles)
            if (name.Equals(file.AsSpan(), StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    internal static bool HasPackage(string directory, IEnumerable<CandidateFile> files, PluginSettings? settings = null)
    {
        directory = Path.TrimEndingDirectorySeparator(directory);
        var names = files.Where(f => f.ReleasePath == null &&
                StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(f.Path), directory))
            .Select(f => Path.GetFileName(f.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (settings ?? PluginSettings.Current).Artifacts.PackageFiles.All(names.Contains);
    }

    internal static bool HasExtension(string directory, IEnumerable<CandidateFile> files, PluginSettings settings)
    {
        var artifacts = settings.Artifacts;
        var directoryPath = Path.TrimEndingDirectorySeparator(directory.AsSpan());
        var manifest = false;
        var companion = false;
        foreach (var file in files)
        {
            if (file.ReleasePath != null) continue;
            var path = file.Path.AsSpan();
            var name = Path.GetFileName(path);
            var isManifest = name.Equals(artifacts.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase);
            var isCompanion = IsExtensionCompanion(name, settings);
            if ((!isManifest && !isCompanion) ||
                !Path.GetDirectoryName(path).Equals(directoryPath, StringComparison.OrdinalIgnoreCase)) continue;
            manifest |= isManifest;
            companion |= isCompanion;
            if (manifest && companion) return true;
        }
        return false;
    }

    internal static HashSet<string>? NestedArtifactDirectories(string root, IReadOnlyList<CandidateFile> files, PluginSettings settings)
    {
        var artifacts = settings.Artifacts;
        var rootPath = Path.TrimEndingDirectorySeparator(root.AsSpan());
        HashSet<string>? packages = null;
        HashSet<string>? extensions = null;
        foreach (var file in files)
        {
            var path = file.Path.AsSpan();
            var name = Path.GetFileName(path);
            var package = name.Equals(artifacts.PackageFiles[0].AsSpan(), StringComparison.OrdinalIgnoreCase);
            var extension = name.Equals(artifacts.ExtensionManifest.AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (!package && !extension) continue;
            var directory = Path.GetDirectoryName(path);
            if (directory.IsEmpty || directory.Equals(rootPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (package) (packages ??= new(StringComparer.OrdinalIgnoreCase)).Add(directory.ToString());
            if (extension) (extensions ??= new(StringComparer.OrdinalIgnoreCase)).Add(directory.ToString());
        }
        if (packages == null && extensions == null) return null;
        HashSet<string>? complete = null;
        foreach (var file in files)
        {
            var path = file.Path.AsSpan();
            var name = Path.GetFileName(path);
            var package = packages != null && name.Equals(artifacts.PackageFiles[1].AsSpan(), StringComparison.OrdinalIgnoreCase);
            var extension = extensions != null && IsExtensionCompanion(name, settings);
            if (!package && !extension) continue;
            var directory = Path.GetDirectoryName(path).ToString();
            if (package && packages!.Contains(directory) || extension && extensions!.Contains(directory))
                (complete ??= new(StringComparer.OrdinalIgnoreCase)).Add(directory);
        }
        return complete;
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

    internal static bool IsTechnicalContext(string path, PluginSettings? settings = null) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => (settings ?? PluginSettings.Current).Recognition.TechnicalDirectories.Contains(Normalize(segment)));

    internal static bool ManagedMatchesFolder(string executable, string folder) =>
        StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileNameWithoutExtension(executable), Path.GetFileName(folder));

    internal static bool IsManagedProductCandidate(string executable, string folder,
        IReadOnlyDictionary<string, CandidateFile> files, PluginSettings? settings = null) =>
        !IsTechnicalContext(Path.GetDirectoryName(executable) ?? folder, settings) && !IsTechnicalContext(folder, settings) &&
        ManagedMatchesFolder(executable, folder) && !IsAuxiliary(executable, settings) && !IsUpdater(executable, settings) &&
        HasManagedBundle(executable, files);
    internal static bool HasAnchor(string name, IEnumerable<CandidateFile> files, PluginSettings? settings = null)
    {
        var list = files.Where(f => f.LaunchLocation).ToArray();
        return list.Any(f => IsUninstaller(f.Path, settings) || IsGameMarker(f.Path, settings) ||
            IsApplicationExecutable(f.Path, settings) && Normalize(Path.GetFileNameWithoutExtension(f.Path)) == Normalize(name));
    }
}

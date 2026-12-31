using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CORE.Library;
using CORE.SystemWatcher;

namespace CORE.Plugins.Configuration;

public sealed record ScanSettings(short MaxScanDepth, short MaxDataScanDepth, short MaxAppIndexerDepth,
    short AppLazyIndexerDepth, ImmutableArray<string> IndexerBlacklist, FrozenSet<string> PriorityFolders);
public sealed record LegacyScanRoot(ESourceType Type, string Path);
public sealed record FolderSettings(FrozenSet<string> Containers, FrozenSet<string> Excluded,
    FrozenSet<string> Support, FrozenSet<string> Cache, FrozenSet<string> Plugin, FrozenSet<string> Artifact);
public sealed record StorageRoleSettings(FrozenSet<string> SaveFolders, FrozenSet<string> PersonalFolders,
    FrozenSet<string> PersonalExtensions, FrozenSet<string> SaveExtensions, FrozenSet<string> SettingsExtensions,
    FrozenSet<string> ExecutableExtensions, FrozenSet<string> ResourceExtensions, FrozenSet<string> SettingsNames,
    FrozenSet<string> ResourceNames, FrozenSet<string> ResourceMedia, FrozenSet<string> CacheFolders,
    FrozenSet<string> TempFolders, FrozenSet<string> BackupExtensions, FrozenSet<string> TempExtensions,
    FrozenSet<string> LogExtensions);
public sealed record MaintenancePair(string Uninstall, string Setup);
public sealed record RecognitionSettings(FrozenSet<string> GameMarkers, FrozenSet<string> PlatformApis,
    FrozenSet<string> TechnicalDirectories, FrozenSet<string> Architectures, FrozenSet<string> SupportDirectories,
    FrozenSet<string> BinaryDirectories, FrozenSet<string> InterfaceDirectories, FrozenSet<string> ProductFolderSuffixes);
public sealed record LaunchRankingSettings(ImmutableArray<string> ArchitectureSuffixes,
    ImmutableArray<string> SupportSuffixes, ImmutableArray<string> TechnicalNames,
    ImmutableArray<string> UtilitySuffixes, ImmutableArray<string> InterfaceSuffixes, ImmutableArray<string> ShellSuffixes,
    ImmutableArray<string> LauncherSuffixes);
public sealed record InstallerCandidateSettings(ImmutableArray<string> NameSubstrings, FrozenSet<string> ExactNames)
{
    public bool Matches(string name) => ExactNames.Contains(name) ||
        NameSubstrings.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));
}
public sealed record ArtifactSettings(FrozenSet<string> PackageExtensions, FrozenSet<string> NugetExtensions,
    FrozenSet<string> PluginExtensions, ImmutableArray<string> PackageFiles, string ExtensionManifest,
    string ExtensionContentTypes, string AssemblyExtension);
public sealed record FolderProfileSettings(string Id, string Type, string Role, string FolderPattern, string FilePattern);
public sealed record ApplicationRuleSettings(string Id, string Folder, string File, string Role, string? Owner, string? ParentFile = null);
public sealed record ArtifactRuleSettings(string Id, string? Folder, string File, DiscoveredArtifactKind Kind);

/// <summary>Validated, immutable settings for bundled plugins. Loading never executes configuration.</summary>
public sealed partial class PluginSettings
{
    private static readonly object Gate = new();
    private static PluginSettings? current;
    public static PluginSettings Current => Volatile.Read(ref current) ?? Initialize();
    public ScanSettings Scan { get; }
    public ImmutableArray<LegacyScanRoot> LegacyScanRoots { get; }
    public FrozenDictionary<string, ImmutableArray<string>> Environment { get; }
    public FolderSettings Folders { get; }
    public StorageRoleSettings StorageRoles { get; }
    public RecognitionSettings Recognition { get; }
    public LaunchRankingSettings LaunchRanking { get; }
    public ExecutablePatternSettings ExecutablePatterns { get; }
    public ImmutableArray<MaintenancePair> MaintenancePairs { get; }
    public InstallerCandidateSettings InstallerCandidates { get; }
    public ArtifactSettings Artifacts { get; }
    public ImmutableArray<FolderProfileSettings> Profiles { get; }
    public ImmutableArray<ApplicationRuleSettings> ApplicationRules { get; }
    public ImmutableArray<ArtifactRuleSettings> ArtifactRules { get; }
    internal IReadOnlyDictionary<string, object> LegacyRules { get; }

    private PluginSettings(Document doc)
    {
        var s = doc.Scan!;
        Scan = new(s.MaxScanDepth!.Value, s.MaxDataScanDepth!.Value, s.MaxAppIndexerDepth!.Value, s.AppLazyIndexerDepth!.Value,
            [.. s.IndexerBlacklist!], Set(s.PriorityFolders));
        LegacyScanRoots = [.. (doc.LegacyScanRoots ?? []).Select(r =>
            new LegacyScanRoot(Enum.Parse<ESourceType>(r.Type!), r.Path!))];
        Environment = doc.Environment!.ToFrozenDictionary(p => p.Key, p => p.Value.ToImmutableArray(), StringComparer.Ordinal);
        var f = doc.Folders!;
        Folders = new(Set(f.Containers), Set(f.Excluded), Set(f.Support), Set(f.Cache), Set(f.Plugin), Set(f.Artifact));
        var roles = doc.StorageRoles!;
        StorageRoles = new(Set(roles.SaveFolders), Set(roles.PersonalFolders),
            Set(roles.PersonalExtensions!.Concat(roles.ResourceMedia!).Concat(roles.BackupExtensions!).ToArray()),
            Set(roles.SaveExtensions), Set(roles.SettingsExtensions), Set(roles.ExecutableExtensions),
            Set(roles.ResourceExtensions), Set(roles.SettingsNames), Set(roles.ResourceNames),
            Set(roles.ResourceMedia), Set(roles.CacheFolders), Set(roles.TempFolders),
            Set(roles.BackupExtensions), Set(roles.TempExtensions), Set(roles.LogExtensions));
        var r = doc.Recognition!;
        ExecutablePatterns = new(doc.ExecutablePatterns!);
        MaintenancePairs = [.. doc.MaintenancePairs!];
        Recognition = new(Set(r.GameMarkers), Set(r.PlatformApis), Set(r.TechnicalDirectories!.Select(DiscoverySignals.Normalize).ToArray()),
            Set(r.Architectures), Set(r.SupportDirectories), Set(r.BinaryDirectories), Set(r.InterfaceDirectories),
            Set(r.ProductFolderSuffixes));
        var l = doc.LaunchRanking!;
        LaunchRanking = new([.. l.ArchitectureSuffixes!.Select(DiscoverySignals.Normalize).OrderByDescending(n => n.Length)],
            [.. l.SupportSuffixes!.Select(DiscoverySignals.Normalize)], [.. l.TechnicalNames!.Select(DiscoverySignals.Normalize)],
            [.. l.UtilitySuffixes!.Select(DiscoverySignals.Normalize)], [.. l.InterfaceSuffixes!.Select(DiscoverySignals.Normalize)],
            [.. l.ShellSuffixes!.Select(DiscoverySignals.Normalize)], [.. l.LauncherSuffixes!.Select(DiscoverySignals.Normalize)]);
        InstallerCandidates = new([.. (doc.InstallerCandidates?.NameSubstrings ?? [])],
            Set(doc.InstallerCandidates?.ExactNames));
        var a = doc.Artifacts!;
        Artifacts = new(Set(a.PackageExtensions), Set(a.NugetExtensions), Set(a.PluginExtensions),
            [.. a.PackageFiles!], a.ExtensionManifest!, a.ExtensionContentTypes!, a.AssemblyExtension!);
        Profiles = [.. doc.Profiles!.Select(p => new FolderProfileSettings(p.Id!, p.Type!, p.Role!, p.FolderPattern!, p.FilePattern!))];
        LegacyRules = LegacyRuleCompiler.Compile(doc.LegacyDetectors!);
        ApplicationRules = [.. doc.ApplicationRules!.Select(p => new ApplicationRuleSettings(p.Id!, p.Folder!, p.File!, p.Role!, p.Owner, p.ParentFile))];
        ArtifactRules = [.. doc.ArtifactRules!.Select(p => new ArtifactRuleSettings(p.Id!, p.Folder, p.File!,
            Enum.Parse<DiscoveredArtifactKind>(p.Kind!)))];
    }

    private static FrozenSet<string> Set(string[]? values) => (values ?? []).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Publishes the validated defaults and optional local additions once per process.</summary>
    public static PluginSettings Initialize()
    {
        lock (Gate)
        {
            if (current is not null) return current;
            var loaded = Load(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration"));
            Volatile.Write(ref current, loaded);
            return loaded;
        }
    }

    private const int MaxBytes = 256 * 1024;

    internal static PluginSettings Load(string directory)
    {
        var defaults = ReadSettings(Path.Combine(directory, "defaults.json"));
        var path = Path.Combine(directory, "additions.json");
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return Parse(defaults); }
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular additions.json file.");
        var additions = ReadSettings(path);
        return ParseWithAdditions(defaults, additions);
    }

    private static byte[] ReadSettings(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Plugin settings exceed the size limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Plugin settings changed while loading.");
        return bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? bytes[3..] : bytes;
    }

    internal static PluginSettings Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Plugin settings exceed the size limit.");
        Document? doc;
        try
        {
            doc = JsonSerializer.Deserialize<Document>(bytes, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                AllowDuplicateProperties = false,
                MaxDepth = 12
            });
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid plugin settings JSON.", ex); }
        if (doc is null || doc.Version != 1 || doc.Scan is null || doc.Environment is null ||
            doc.Folders is null || doc.Artifacts is null || doc.Profiles is null || doc.LegacyDetectors is null ||
            doc.ApplicationRules is null || doc.ArtifactRules is null || doc.Recognition is null ||
            doc.ExecutablePatterns is null || doc.LaunchRanking is null || doc.StorageRoles is null)
            throw new InvalidDataException("Incomplete or unsupported plugin settings.");
        if (doc.MaintenancePairs is not { Length: > 0 and <= 64 } || doc.MaintenancePairs.Any(p => p == null))
            throw new InvalidDataException("Invalid maintenance pairs.");
        var tokens = doc.MaintenancePairs.SelectMany(p => new[] { p.Uninstall, p.Setup }).ToArray();
        ValidateStrings(tokens);
        if (tokens.Any(t => !t.All(char.IsLetterOrDigit)))
            throw new InvalidDataException("Maintenance pairs require single-word names.");
        var roles = doc.StorageRoles;
        foreach (var list in new[] { roles.SaveFolders, roles.PersonalFolders, roles.SettingsNames,
                     roles.ResourceNames, roles.CacheFolders, roles.TempFolders })
        {
            ValidateStrings(list);
            if (list!.Any(n => !LiteralFileName(n)))
                throw new InvalidDataException("Invalid storage role names.");
        }
        foreach (var list in new[] { roles.PersonalExtensions, roles.SaveExtensions, roles.SettingsExtensions,
                     roles.ExecutableExtensions, roles.ResourceExtensions, roles.ResourceMedia,
                     roles.BackupExtensions, roles.TempExtensions, roles.LogExtensions })
        {
            ValidateStrings(list);
            if (list!.Any(n => !Extension(n)))
                throw new InvalidDataException("Invalid storage role extensions.");
        }
        var s = doc.Scan;
        if (s.MaxScanDepth is null or < 0 or > 16 || s.MaxDataScanDepth is null or < 0 or > 16 ||
            s.MaxAppIndexerDepth is null or < 0 or > 16 || s.AppLazyIndexerDepth is null or < 0 or > 16)
            throw new InvalidDataException("Scan depth is outside the supported range.");
        if (doc.LegacyScanRoots is { } roots && (roots.Length > 64 || roots.Any(r => r is null ||
            r.Type is not ("ProgramsDir" or "GameDir") || !LegacyPath(r.Path)) ||
            roots.Select(r => r.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != roots.Length))
            throw new InvalidDataException("Invalid legacy scan roots.");
        ValidateStrings(s.IndexerBlacklist, patterns: true);
        if (s.PriorityFolders is { } priority && (priority.Length > 64 ||
            priority.Any(n => !Name(n) || n != n.Trim() || n.EndsWith('.')) ||
            priority.Distinct(StringComparer.OrdinalIgnoreCase).Count() != priority.Length))
            throw new InvalidDataException("Invalid priority folders.");
        string[] envKeys = ["systemDrive", "systemRoot", "appData", "user", "home", "programData", "programFiles", "commonFiles", "temp"];
        if (doc.Environment.Count != envKeys.Length || envKeys.Any(k => !doc.Environment.ContainsKey(k)))
            throw new InvalidDataException("Invalid environment categories.");
        foreach (var pair in doc.Environment)
        {
            ValidateStrings(pair.Value);
            if (pair.Value.Length < (pair.Key is "programFiles" or "commonFiles" ? 2 : 1))
                throw new InvalidDataException("Missing environment names.");
        }
        var f = doc.Folders;
        foreach (var list in new[] { f.Containers, f.Excluded, f.Support, f.Cache, f.Plugin, f.Artifact })
            ValidateStrings(list);
        var recognition = doc.Recognition;
        foreach (var list in new[] { recognition.GameMarkers, recognition.PlatformApis,
                     recognition.TechnicalDirectories, recognition.Architectures, recognition.SupportDirectories,
                     recognition.BinaryDirectories, recognition.InterfaceDirectories, recognition.ProductFolderSuffixes })
            ValidateStrings(list);
        if (recognition.ProductFolderSuffixes!.Any(s => !s.All(char.IsLetterOrDigit)))
            throw new InvalidDataException("Expected single-word product folder suffixes.");
        var directoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in new[] { recognition.BinaryDirectories, recognition.InterfaceDirectories,
                     recognition.SupportDirectories, recognition.Architectures })
            foreach (var name in group!)
                if (!LiteralFileName(name) || !directoryNames.Add(name))
                    throw new InvalidDataException("Invalid or overlapping recognition directories.");
        var technicalNames = recognition.TechnicalDirectories!.Select(DiscoverySignals.Normalize).ToArray();
        if (technicalNames.Any(n => n.Length == 0) ||
            technicalNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != technicalNames.Length)
            throw new InvalidDataException("Invalid normalized technical directories.");
        var ranking = doc.LaunchRanking;
        var rankingGroups = new[] { ranking.ArchitectureSuffixes, ranking.SupportSuffixes, ranking.TechnicalNames,
            ranking.UtilitySuffixes, ranking.InterfaceSuffixes, ranking.ShellSuffixes, ranking.LauncherSuffixes };
        foreach (var group in rankingGroups)
        {
            ValidateStrings(group);
            var normalized = group!.Select(DiscoverySignals.Normalize).ToArray();
            if (normalized.Any(n => n.Length == 0) || normalized.Distinct(StringComparer.OrdinalIgnoreCase).Count() != normalized.Length)
                throw new InvalidDataException("Invalid normalized launch ranking names.");
        }
        var distinctRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in new[] { ranking.ArchitectureSuffixes, ranking.UtilitySuffixes, ranking.InterfaceSuffixes, ranking.ShellSuffixes })
            foreach (var name in group!)
                if (!distinctRoles.Add(DiscoverySignals.Normalize(name)))
                    throw new InvalidDataException("Overlapping launch ranking suffix groups.");
        foreach (var name in ranking.SupportSuffixes!)
            distinctRoles.Add(DiscoverySignals.Normalize(name));
        foreach (var name in ranking.LauncherSuffixes!)
            if (!distinctRoles.Add(DiscoverySignals.Normalize(name)))
                throw new InvalidDataException("Overlapping launch ranking suffix groups.");
        if (doc.InstallerCandidates is { } candidates)
        {
            ValidateCandidateNames(candidates.NameSubstrings);
            ValidateCandidateNames(candidates.ExactNames);
        }
        var a = doc.Artifacts;
        foreach (var list in new[] { a.PackageExtensions, a.NugetExtensions, a.PluginExtensions, a.PackageFiles })
            ValidateStrings(list);
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in a.PackageExtensions!.Concat(a.NugetExtensions!).Concat(a.PluginExtensions!))
            if (!Extension(extension) || !extensions.Add(extension))
                throw new InvalidDataException("Invalid or overlapping artifact extensions.");
        if (a.PackageFiles!.Length != 2 || !Name(a.ExtensionManifest) || !Name(a.ExtensionContentTypes) ||
            !Extension(a.AssemblyExtension))
            throw new InvalidDataException("Invalid artifact settings.");
        if (doc.Profiles.Length is 0 or > 64 || doc.Profiles.Any(p => p is null ||
            !Name(p.Id) || !Name(p.Role) || p.Type is not ("Config" or "Data" or "Cache" or "Logs") ||
            !Pattern(p.FolderPattern) || !Pattern(p.FilePattern)) ||
            doc.Profiles.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != doc.Profiles.Length)
            throw new InvalidDataException("Invalid folder profiles.");
        if (doc.ApplicationRules.Length > 256 || doc.ApplicationRules.Any(p => p is null ||
            !Id(p.Id) || !Name(p.Folder) || !Glob(p.File) || !Name(p.Role) || (p.Owner != null && !Name(p.Owner)) ||
            (p.ParentFile != null && !LiteralFileName(p.ParentFile))) ||
            doc.ApplicationRules.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != doc.ApplicationRules.Length)
            throw new InvalidDataException("Invalid application rules.");
        if (doc.ArtifactRules.Length > 256 || doc.ArtifactRules.Any(p => p is null ||
            !Id(p.Id) || (p.Folder != null && !Name(p.Folder)) || !Glob(p.File) ||
            p.Kind is not ("WindowsPackage" or "PackageArchive" or "Plugin" or "Extension" or "NuGetPackage")) ||
            doc.ArtifactRules.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != doc.ArtifactRules.Length)
            throw new InvalidDataException("Invalid artifact rules.");
        return new(doc);
    }

    private static bool Name(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 &&
        value is not "." and not ".." && !value.Any(c => char.IsControl(c) || "<>:\\/\"|?*".Contains(c));
    internal static bool LiteralFileName(string? value) => Name(value) && value == value!.Trim() && !value.EndsWith('.');
    private static bool LegacyPath(string? value) => value is { Length: >= 4 and <= 240 } &&
        char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] == '\\' &&
        value[3..].Split('\\').All(Name);
    private static bool Extension(string? value) => Name(value) && value![0] == '.' &&
        value.Length > 1 && value.Skip(1).All(char.IsAsciiLetterOrDigit);
    private static bool Id(string? value) => value is { Length: > 0 and <= 64 } &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
    private static bool Glob(string? value) => value is { Length: > 0 and <= 128 } &&
        value is not "." and not ".." && !value.Any(c => char.IsControl(c) || "<>:\\/\"|".Contains(c));
    private static bool Pattern(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 256 || value.Any(char.IsControl)) return false;
        try { _ = new Regex(value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); return true; }
        catch (ArgumentException) { return false; }
    }
    private static void ValidateStrings(string[]? values, bool patterns = false)
    {
        if (values is null || values.Length is 0 or > 256 ||
            values.Any(v => patterns ? !Pattern(v) : !Name(v)) ||
            values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
            throw new InvalidDataException("Invalid settings list.");
    }

    private static void ValidateCandidateNames(string[]? values)
    {
        if (values is null || values.Length > 256 ||
            values.Any(v => !Name(v) || v != v.Trim() || v.EndsWith('.')) ||
            values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
            throw new InvalidDataException("Invalid installer candidate names.");
    }

    private sealed record Document(int Version, ScanDocument? Scan, Dictionary<string, string[]>? Environment,
        FolderDocument? Folders, ArtifactDocument? Artifacts, ProfileDocument[]? Profiles,
        Dictionary<string, JsonElement>? LegacyDetectors, ApplicationDocument[]? ApplicationRules,
        ArtifactRuleDocument[]? ArtifactRules, LegacyRootDocument[]? LegacyScanRoots, RecognitionDocument? Recognition,
        InstallerCandidateDocument? InstallerCandidates, ExecutablePatternDocument? ExecutablePatterns, LaunchRankingDocument? LaunchRanking,
        StorageRoleDocument? StorageRoles, MaintenancePair[]? MaintenancePairs);
    private sealed record StorageRoleDocument(string[]? SaveFolders, string[]? PersonalFolders,
        string[]? PersonalExtensions, string[]? SaveExtensions, string[]? SettingsExtensions,
        string[]? ExecutableExtensions, string[]? ResourceExtensions, string[]? SettingsNames,
        string[]? ResourceNames, string[]? ResourceMedia, string[]? CacheFolders, string[]? TempFolders,
        string[]? BackupExtensions, string[]? TempExtensions, string[]? LogExtensions);
    private sealed record LaunchRankingDocument(string[]? ArchitectureSuffixes, string[]? SupportSuffixes,
        string[]? TechnicalNames, string[]? UtilitySuffixes, string[]? InterfaceSuffixes, string[]? ShellSuffixes,
        string[]? LauncherSuffixes);
    internal sealed record ExecutablePatternDocument(string? Utility, string? Uninstaller, string? BareUninstall,
        string? UninstallerPrefix, string? EmbeddedUninstall, string? SeparatedUninstall,
        string? Version, string? ProductVersionSuffix, string? Shipping, string? Updater, string? Auxiliary, string? SourceMaintenance);
    private sealed record InstallerCandidateDocument(string[]? NameSubstrings, string[]? ExactNames);
    private sealed record RecognitionDocument(string[]? GameMarkers, string[]? PlatformApis,
        string[]? TechnicalDirectories, string[]? Architectures, string[]? SupportDirectories,
        string[]? BinaryDirectories, string[]? InterfaceDirectories, string[]? ProductFolderSuffixes);
    private sealed record LegacyRootDocument(string? Type, string? Path);
    private sealed record ScanDocument(short? MaxScanDepth, short? MaxDataScanDepth, short? MaxAppIndexerDepth,
        short? AppLazyIndexerDepth, string[]? IndexerBlacklist, string[]? PriorityFolders);
    private sealed record FolderDocument(string[]? Containers, string[]? Excluded, string[]? Support,
        string[]? Cache, string[]? Plugin, string[]? Artifact);
    private sealed record ArtifactDocument(string[]? PackageExtensions, string[]? NugetExtensions,
        string[]? PluginExtensions, string[]? PackageFiles, string? ExtensionManifest,
        string? ExtensionContentTypes, string? AssemblyExtension);
    private sealed record ProfileDocument(string? Id, string? Type, string? Role, string? FolderPattern, string? FilePattern);
    private sealed record ApplicationDocument(string? Id, string? Folder, string? File, string? Role, string? Owner, string? ParentFile);
    private sealed record ArtifactRuleDocument(string? Id, string? Folder, string? File, string? Kind);
}

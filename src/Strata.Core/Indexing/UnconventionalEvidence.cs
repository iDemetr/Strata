using CORE.Library;
using CORE.Plugins.Configuration;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace CORE.Indexing;

[JsonConverter(typeof(JsonStringEnumConverter<UnconventionalSourceKind>))]
public enum UnconventionalSourceKind { Registry, ApplicationManifest, SteamManifest }

[JsonConverter(typeof(JsonStringEnumConverter<UnconventionalState>))]
public enum UnconventionalState { Observed, Stale, Missing, Incomplete, Invalidated, Invalid }

/// <summary>Explicitly supplied data. ObservedUtc must equal the snapshot epoch.
/// SourcePath is a label, never opened.</summary>
public sealed record UnconventionalSource([property: JsonRequired] UnconventionalSourceKind Kind, string SourcePath,
    string Content, DateTimeOffset ObservedUtc, DateTimeOffset? SourceLastWriteUtc);

public sealed record UnconventionalCandidate(string ProductId, string Name, string Directory,
    UnconventionalSourceKind Kind, string SourcePath, DateTimeOffset ObservedUtc,
    UnconventionalState State, string[] Conflicts, string[] Executables)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecordedDirectory { get; init; }
    public string? Version { get; init; }
    public bool CurrentSourceAndDirectory { get; init; }
}

public sealed record IndexedExecutableObservation(string Path, UnconventionalState State);

public sealed record UnconventionalReport(string[] Roots, IndexIssue[] Issues,
    UnconventionalCandidate[] Candidates, string[] Rejected, IndexedExecutableObservation[] Executables);

/// <summary>Evaluate supplied records against a saved index. Never opens a source or target.</summary>
public static class UnconventionalEvidence
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    public const int MaxContentChars = 1_048_576;
    public const int MaxSources = 4096;

    private sealed record Parsed(string Id, string Name, string Directory, string? Version = null);
    private sealed record RegistryRecord(string DisplayName, string InstallLocation, string? DisplayVersion);

    public static UnconventionalReport Evaluate(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource> sources, bool includeRegistry = false)
        => Evaluate(index, sources, includeRegistry, null, true);

    internal static UnconventionalReport Evaluate(PathIndexDocument index,
        IReadOnlyList<UnconventionalSource> sources, bool includeRegistry,
        Dictionary<string, IndexEntry>? indexedEntries, bool includeExecutableObservations, PluginSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count > MaxSources) throw new ArgumentException("Too many sources.");
        var entries = indexedEntries ?? index.Entries.ToDictionary(e => e.Path, Paths);
        var resolver = new PathIndex.SavedScopeResolver(index);
        var issues = index.Issues.Select(i => i.Path).ToHashSet(Paths);
        bool Within(string p, string root) => Paths.Equals(p, root) ||
            p.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (issues.Contains(p) || entries.TryGetValue(p, out var e) && e.IsDirectory && e.Stale) return true;
            return false;
        }
        var executableFiles = entries.Values.Where(e => !e.IsDirectory &&
            e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToArray();
        var currentExecutables = executableFiles.Where(e => !e.Stale && !Blocked(e.Path) && Path.GetDirectoryName(e.Path) != null)
            .ToLookup(e => Path.GetDirectoryName(e.Path)!, Paths);
        settings ??= PluginSettings.Current;
        var eligible = new Dictionary<string, string[]>(Paths);
        string[] SourceExecutables(string recordedDir, string dir)
        {
            if (eligible.TryGetValue(recordedDir, out var saved)) return [.. saved];
            // Only observations current for this mount may supply a maintenance
            // peer. Apply the source-specific exclusion after resolving pairs.
            var paths = currentExecutables[dir]
                .Concat(settings.Recognition.BinaryDirectories.SelectMany(binary => currentExecutables[Path.Combine(dir, binary)]))
                .Where(e => resolver.ObservationCurrent(recordedDir, dir, e.LastSeenUtc))
                .Select(e => e.Path).ToArray();
            if (paths.Length == 0) return [];
            var tools = new MaintenanceEvidence(paths, settings);
            var folder = Path.GetFileName(dir);
            return eligible[recordedDir] = paths.Where(path => !tools.IsMaintenance(path) &&
                !DiscoverySignals.IsUnresolvedMaintenanceName(path, folder, settings) &&
                !settings.ExecutablePatterns.SourceMaintenance.IsMatch(Path.GetFileNameWithoutExtension(path)))
                .Order(Paths).ToArray();
        }
        var result = new List<UnconventionalCandidate>();
        var rejected = new List<string>();
        foreach (var source in sources)
        {
            if (source == null || !Enum.IsDefined(source.Kind) || string.IsNullOrWhiteSpace(source.SourcePath) ||
                source.Content == null || source.Content.Length > MaxContentChars || source.ObservedUtc == default)
            { rejected.Add("InvalidSource"); continue; }
            if (source.Kind == UnconventionalSourceKind.Registry && !includeRegistry)
            { rejected.Add("RegistryNotSelected: " + source.SourcePath); continue; }
            try
            {
                Parsed parsed = source.Kind switch
                {
                    UnconventionalSourceKind.Registry => ParseRegistry(source),
                    UnconventionalSourceKind.ApplicationManifest => ParseAppx(source),
                    UnconventionalSourceKind.SteamManifest => ParseSteam(source),
                    _ => throw new FormatException()
                };
                var recordedDir = Path.TrimEndingDirectorySeparator(parsed.Directory);
                if (!Canonical(source.Kind == UnconventionalSourceKind.Registry ? recordedDir : parsed.Directory))
                    throw new FormatException();
                bool resolved = resolver.TryResolveObservation(parsed.Directory, source.ObservedUtc, Blocked, out var dir);
                var state = UnconventionalState.Observed;
                if (!resolved || !index.Roots.Any(root => Within(dir, root)))
                    state = UnconventionalState.Incomplete;
                else if (!entries.TryGetValue(dir, out var target) || !target.IsDirectory)
                    state = UnconventionalState.Missing;
                else if (target.Stale) state = UnconventionalState.Stale;
                else if (!resolver.ObservationCurrent(parsed.Directory, dir, target.LastSeenUtc))
                    state = UnconventionalState.Incomplete;
                if (source.Kind != UnconventionalSourceKind.Registry)
                {
                    if (!Canonical(source.SourcePath) ||
                        !resolver.TryResolveObservation(source.SourcePath, source.ObservedUtc, Blocked, out var sourceFile) ||
                        !entries.TryGetValue(sourceFile, out var file) || file.IsDirectory)
                        state = UnconventionalState.Incomplete;
                    else if (file.Stale) state = UnconventionalState.Stale;
                    else if (!resolver.ObservationCurrent(source.SourcePath, sourceFile, file.LastSeenUtc) ||
                             source.SourceLastWriteUtc == null || file.LastWriteUtc == null)
                        state = UnconventionalState.Incomplete;
                    else if (file.LastWriteUtc != source.SourceLastWriteUtc)
                        state = UnconventionalState.Invalidated;
                }
                // An invalidated claim remains visible at its recorded location only.
                if (source.ObservedUtc != index.RefreshedUtc || source.ObservedUtc > DateTimeOffset.UtcNow)
                    state = UnconventionalState.Invalidated;
                bool currentSourceAndDirectory = state == UnconventionalState.Observed;
                if (!currentSourceAndDirectory) dir = recordedDir;
                var executables = currentSourceAndDirectory ? SourceExecutables(recordedDir, dir) : [];
                if (currentSourceAndDirectory && executables.Length == 0)
                    state = UnconventionalState.Incomplete;
                result.Add(new(parsed.Id, parsed.Name, dir, source.Kind, source.SourcePath,
                    source.ObservedUtc, state, [], executables)
                    { RecordedDirectory = !Paths.Equals(parsed.Directory, dir) ? parsed.Directory : null,
                        Version = VersionEvidence(parsed.Version), CurrentSourceAndDirectory = currentSourceAndDirectory });
            }
            catch (Exception ex) when (ex is FormatException or JsonException or XmlException or ArgumentException or
                NotSupportedException or IOException or InvalidOperationException)
            { rejected.Add("InvalidSource: " + source.SourcePath); }
        }
        // Keep each source and path independent. Different product claims on one directory conflict.
        static bool IsConflict(UnconventionalCandidate a, UnconventionalCandidate b)
        {
            bool sameDirectory = Paths.Equals(a.Directory, b.Directory);
            bool sameSource = a.Kind == b.Kind && Paths.Equals(a.SourcePath, b.SourcePath);
            bool sameProduct = Paths.Equals(a.ProductId, b.ProductId);
            if (!a.CurrentSourceAndDirectory || !b.CurrentSourceAndDirectory ||
                (!sameDirectory && !sameSource) || a.ObservedUtc != b.ObservedUtc)
                return false;
            if (!sameDirectory || !sameProduct || !Paths.Equals(a.Name, b.Name)) return true;
            return a.Version != null && b.Version != null && !StringComparer.Ordinal.Equals(a.Version, b.Version);
        }
        var byDirectory = result.ToLookup(c => c.Directory, Paths);
        var bySource = result.ToLookup(c => c.Kind + ":" + c.SourcePath, Paths);
        var candidates = result.Select(c => c with
        {
            Conflicts = LimitConflicts(byDirectory[c.Directory].Concat(bySource[c.Kind + ":" + c.SourcePath])
                .Distinct().Where(other => IsConflict(c, other))
                .Select(other => other.ProductId + " @ " + other.Directory + " (" + other.Name + "; version: " + (other.Version ?? "unknown") + ")")
                .Distinct(Paths).Take(9).Order(Paths))
        }).OrderBy(c => c.Directory, Paths).ThenBy(c => c.SourcePath, Paths).ToArray();
        var executableObservations = !includeExecutableObservations ? [] : executableFiles.Where(e => index.Roots.Any(root => Within(e.Path, root)))
            .Select(e => new IndexedExecutableObservation(e.Path, e.Stale ? UnconventionalState.Stale :
                Blocked(e.Path) ? UnconventionalState.Incomplete : UnconventionalState.Observed))
            .OrderBy(e => e.Path, Paths).ToArray();
        return new(index.Roots, index.Issues, candidates, rejected.ToArray(), executableObservations);
    }

    private static bool Canonical(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && Paths.Equals(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));

    // Untrusted display evidence only. Discard invalid values rather than truncating distinct versions.
    internal static string? VersionEvidence(string? value) => value is { Length: > 0 and <= 128 } &&
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl) ? value : null;

    private static string[] LimitConflicts(IEnumerable<string> conflicts)
    {
        var first = conflicts.Take(9).ToArray();
        return first.Length > 8 ? [.. first.Take(8), "Additional conflicts omitted"] : first;
    }

    private static Parsed ParseRegistry(UnconventionalSource source)
    {
        const string prefix = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
        const string userPrefix = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
        var key = source.SourcePath;
        var suffix = key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? key[prefix.Length..] :
            key.StartsWith(userPrefix, StringComparison.OrdinalIgnoreCase) ? key[userPrefix.Length..] : "";
        if (suffix.Length == 0 || suffix.Contains('\\')) throw new FormatException();
        var record = JsonSerializer.Deserialize<RegistryRecord>(source.Content, new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false
        });
        if (record == null || string.IsNullOrWhiteSpace(record.DisplayName) ||
            string.IsNullOrWhiteSpace(record.InstallLocation)) throw new FormatException();
        return new("registry:" + key, record.DisplayName, record.InstallLocation, record.DisplayVersion);
    }

    private static Parsed ParseAppx(UnconventionalSource source)
    {
        if (!Paths.Equals(Path.GetFileName(source.SourcePath), "AppxManifest.xml")) throw new FormatException();
        using var reader = XmlReader.Create(new StringReader(source.Content), new XmlReaderSettings
        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxContentChars });
        var root = XDocument.Load(reader).Root;
        if (root == null || root.Name.LocalName != "Package") throw new FormatException();
        var identities = root.Elements().Where(e => e.Name.LocalName == "Identity").ToArray();
        if (identities.Length != 1) throw new FormatException();
        var name = (string?)identities[0].Attribute("Name");
        if (string.IsNullOrWhiteSpace(name)) throw new FormatException();
        var publisher = (string?)identities[0].Attribute("Publisher");
        var id = string.IsNullOrWhiteSpace(publisher) ? "appx:" + name :
            "appx-publisher:" + name.Length + ":" + name + ":" + publisher;
        return new(id, name, Path.GetDirectoryName(source.SourcePath) ?? throw new FormatException(),
            (string?)identities[0].Attribute("Version"));
    }

    private static Parsed ParseSteam(UnconventionalSource source)
    {
        var file = Path.GetFileName(source.SourcePath);
        if (!file.StartsWith("appmanifest_", StringComparison.OrdinalIgnoreCase) ||
            !file.EndsWith(".acf", StringComparison.OrdinalIgnoreCase)) throw new FormatException();
        var id = file[12..^4];
        if (id.Length == 0 || !id.All(char.IsAsciiDigit)) throw new FormatException();
        var steamapps = Path.GetDirectoryName(source.SourcePath);
        if (!Paths.Equals(Path.GetFileName(steamapps), "steamapps")) throw new FormatException();
        var fields = SteamFields.Parse(source.Content);
        if (!fields.TryGetValue("appid", out var appId) || appId != id ||
            !fields.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name) ||
            !fields.TryGetValue("installdir", out var folder) || string.IsNullOrWhiteSpace(folder) ||
            folder is "." or ".." || folder.IndexOfAny(['\\', '/', ':']) >= 0)
            throw new FormatException();
        return new("steam:" + id, name, Path.Combine(steamapps!, "common", folder));
    }

    // Parse the flat AppState fields used by Steam app manifests. Nested objects are skipped.
    private static class SteamFields
    {
        internal static Dictionary<string, string> Parse(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                if (text[i] is '{' or '}') { tokens.Add(text[i++].ToString()); continue; }
                if (text[i++] != '"') throw new FormatException();
                var value = new System.Text.StringBuilder();
                bool closed = false;
                while (i < text.Length)
                {
                    var c = text[i++];
                    if (c == '"') { closed = true; break; }
                    if (c == '\\' && i < text.Length && text[i] is '\\' or '"') c = text[i++];
                    value.Append(c);
                }
                if (!closed) throw new FormatException();
                tokens.Add(value.ToString());
            }
            if (tokens.Count < 4 || !Paths.Equals(tokens[0], "AppState") || tokens[1] != "{")
                throw new FormatException();
            var fields = new Dictionary<string, string>(Paths);
            var position = 2;
            void ReadObject(int depth)
            {
                if (depth > 32) throw new FormatException();
                while (position < tokens.Count && tokens[position] != "}")
                {
                    var key = tokens[position++];
                    if (key == "{" || position >= tokens.Count) throw new FormatException();
                    var value = tokens[position++];
                    if (value == "{") ReadObject(depth + 1);
                    else if (value == "}" || depth == 0 && !fields.TryAdd(key, value)) throw new FormatException();
                }
                if (position >= tokens.Count || tokens[position++] != "}") throw new FormatException();
            }
            ReadObject(0);
            if (position != tokens.Count) throw new FormatException();
            return fields;
        }
    }
}

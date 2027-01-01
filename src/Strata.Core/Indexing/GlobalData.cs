using CORE.Entities;
using CORE.History;
using CORE.Library;
using CORE.Modules;
using Microsoft.Data.Sqlite;

namespace CORE.Indexing;

public sealed record GlobalDataFile(string Path, string Role, ObservationState State, long? SizeBytes,
    string[] Sources, IndexedDataAssociation[] Associations, DataValueAssessment[] Assessments)
{
    public string[] Roles { get; init; } = [];
}
public sealed record GlobalDataGroup(string Path, string Role, ObservationState State, long Files, long KnownBytes,
    long UnknownSizeFiles, string[] Sources, IndexedDataAssociation[] Associations, DataValueAssessment[] Assessments)
{
    public string[] Roles { get; init; } = [];
}
public sealed record GlobalDataReport(GlobalDataGroup[] Groups, long Total, int Offset, int Limit,
    DateTimeOffset RefreshedUtc, IndexIssue[] Issues, string[] VolumeFailures)
{
    public string[] Roots { get; init; } = [];
    public string[] PathGaps { get; init; } = [];
}
public sealed record GlobalDataFiles(GlobalDataFile[] Files, long Total, int Offset, int Limit,
    DateTimeOffset RefreshedUtc, IndexIssue[] Issues, ResourceSelection? Selection)
{
    public string[] Roots { get; init; } = [];
    public string[] PathGaps { get; init; } = [];
    public string[] VolumeFailures { get; init; } = [];
}

public static partial class PathIndex
{
    // Study-only access. The caller must supply an immutable, local snapshot.
    internal static T ReadImmutableStudy<T>(string path, Func<PathIndexDocument, Func<IEnumerable<IndexEntry>>, string, T> measure)
    {
        path = Full(path);
        EnsurePlainParent(path);
        EnsurePlainFile(path);
        CheckSidecars(path);
        var uri = new Uri(path).AbsoluteUri + "?immutable=1";
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = uri, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        connection.Open();
        connection.EnableExtensions(false);
        RegisterPathCollation(connection);
        using (var setup = connection.CreateCommand())
        {
            setup.CommandText = "PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;";
            setup.ExecuteNonQuery();
        }
        using var transaction = connection.BeginTransaction(deferred: true);
        CheckDatabaseSchema(connection, transaction);
        var (header, revision) = ReadHeader(connection, transaction);
        var result = measure(header, () => ReadGlobalEntries(connection, transaction, header), revision);
        transaction.Commit();
        CheckSidecars(path);
        return result;
    }

    internal static GlobalDataFiles DiscoverStudyData(PathIndexDocument header, Func<IEnumerable<IndexEntry>> read,
        ModuleRegistry modules) => DiscoverFiles(header, read, modules, null, null, null, null, null,
            int.MaxValue, 0, null, all: true);

    // Repeated reads share one SQLite transaction. Legacy JSON is decoded once.
    private static T ReadGlobal<T>(string path, Func<PathIndexDocument, Func<IEnumerable<IndexEntry>>, T> measure)
    {
        path = Full(path);
        if (!IsDatabase(path))
        {
            var doc = Decode(File.ReadAllBytes(path));
            return measure(doc, () => doc.Entries);
        }
        using var connection = OpenIndexDatabase(path, false);
        using var transaction = connection.BeginTransaction(deferred: true);
        CheckDatabaseSchema(connection, transaction);
        var header = ReadHeader(connection, transaction).Document;
        var result = measure(header, () => ReadGlobalEntries(connection, transaction, header));
        transaction.Commit();
        return result;
    }

    private static IEnumerable<IndexEntry> ReadGlobalEntries(SqliteConnection connection,
        SqliteTransaction transaction, PathIndexDocument header)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {EntryColumns} FROM Entries ORDER BY Path";
        using var reader = command.ExecuteReader();
        string? previous = null;
        while (reader.Read())
        {
            var entry = ReadEntry(reader);
            if (!ValidEntry(entry, header.Roots) || previous != null && Paths.Compare(previous, entry.Path) >= 0)
                throw new InvalidDataException("Invalid path index.");
            previous = entry.Path;
            yield return entry;
        }
    }

    private sealed record GlobalContextData(DataAssociationResult Links, ILookup<string, IndexedDataAssociation> ByPath,
        HashSet<string> Blocked, HashSet<string> Repositories, Dictionary<string, string[]> Exclusions,
        Dictionary<string, IndexEntry> Observations, DateTimeOffset RefreshedUtc,
        GlobalDetectorFactLookup DetectorFacts, GroupDataContext Groups);

    private static bool GlobalProgram(string path, ModuleRegistry modules) =>
        Path.GetFileName(path).Split('.').Skip(1).Any(part => modules.StorageRoles.ExecutableExtensions.Contains("." + part));

    private static DataValueContext GlobalGroup(IndexEntry entry, GlobalContextData context, ModuleRegistry modules) =>
        !context.Groups.IsRelevant(entry.Path) ? GroupDataContext.Empty :
            context.Groups.Explain(entry.Path, GlobalProgram(entry.Path, modules), historical: GlobalState(entry, context) != ObservationState.Fresh);

    private static GlobalContextData GlobalContext(PathIndexDocument header, Func<IEnumerable<IndexEntry>> read, ModuleRegistry modules,
        ProductCatalog? catalog, ProductDataEvidence? evidence, UserSelections? selections, InstallationPassport[]? passports)
    {
        if (evidence != null) ProductData.Validate(evidence);
        if (catalog != null) ProductCards.Validate(catalog.Products, catalog.Entries);
        selections?.Validate();
        var relevant = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in evidence?.Installations ?? []) relevant.Add(i.Executable);
        foreach (var l in evidence?.Links ?? [])
        {
            relevant.Add(l.Path);
            if (l.SourcePath != null) relevant.Add(l.SourcePath);
        }
        foreach (var r in evidence?.Rules ?? []) if (r.SourcePath != null) relevant.Add(r.SourcePath);
        foreach (var c in catalog?.Entries ?? []) relevant.Add(Path.Combine(c.Path, c.Executable));
        var compact = new List<IndexEntry>();
        var repositories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var markers = new List<(string Root, string Marker)>();
        var contextFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groups = new GroupDataContext(modules.StorageRoles);
        var blocked = header.Issues.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in read())
        {
            if (e.IsDirectory && e.Stale) blocked.Add(e.Path);
            if (!e.IsDirectory && groups.IsRelevant(e.Path) && !GlobalProgram(e.Path, modules))
                groups.Observe(e.Path, e.Stale || IsBlocked(e.Path, blocked));
            if (!e.Stale && Path.GetDirectoryName(e.Path) is { } repo &&
                (Path.GetFileName(e.Path).Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                 !e.IsDirectory && (e.Path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) ||
                     e.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                     new[] { "pyproject.toml", "Cargo.toml", "CMakeLists.txt", "project.godot" }
                         .Contains(Path.GetFileName(e.Path), StringComparer.OrdinalIgnoreCase) ||
                     e.Path.EndsWith(".uproject", StringComparison.OrdinalIgnoreCase)))) markers.Add((repo, e.Path));
            bool contextFile = false;
            if (!e.IsDirectory && DataAssociations.IsDataRole(e.Path, modules.StorageRoles))
                foreach (var scope in DataAssociations.ContextScopes(e.Path))
                    contextFile |= contextFiles.Add(scope.Path + "|" + StorageRoles.Explain(e.Path, modules.StorageRoles).Role + "|" + e.Stale);
            if (relevant.Contains(e.Path) || !e.IsDirectory && e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                contextFile)
                compact.Add(e);
        }
        for (int i = 0; i < compact.Count; i++)
            if (IsBlocked(compact[i].Path, blocked)) compact[i] = compact[i] with { Stale = true };
        var links = DataAssociations.Build(header with { Entries = compact.ToArray() }, catalog, evidence, selections, passports, modules.StorageRoles);
        var exclusions = (catalog?.Entries ?? []).ToDictionary(c => $"copy:{c.Id:N}", c => c.Exclusions, StringComparer.Ordinal);
        foreach (var marker in markers)
            if (!IsBlocked(marker.Marker, blocked)) repositories.Add(marker.Root);
        var detectorFacts = GlobalDetectorFacts.Build(header, read, modules, catalog, evidence, selections, blocked);
        return new(links, links.Associations.ToLookup(a => a.Path, StringComparer.OrdinalIgnoreCase), blocked, repositories, exclusions,
            compact.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase), header.RefreshedUtc, detectorFacts, groups);
    }

    private static IEnumerable<IndexedDataAssociation> GlobalLinks(string path, GlobalContextData context)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            foreach (var link in context.ByPath[p])
                if (!context.Exclusions.TryGetValue(link.InstallationId, out var excluded) ||
                    !excluded.Any(x => EntityGraph.Within(path, x))) yield return link;
        if (context.DetectorFacts.TryGetValue(path, out var detector))
            foreach (var link in detector.Links)
                if (!context.Exclusions.TryGetValue(link.From, out var excluded) || !excluded.Any(x => EntityGraph.Within(path, x)))
                    yield return new(path, link.From, link.Kind.ToString(), link.Evidence.Source,
                    link.Evidence.Status, link.Evidence.Reason, link.Evidence.ObservedUtc);
    }

    private static ObservationState GlobalState(IndexEntry entry, GlobalContextData context)
    {
        if (entry.Stale) return ObservationState.Stale;
        return IsBlocked(entry.Path, context.Blocked) ? ObservationState.Stale : ObservationState.Fresh;
    }

    private static bool IsBlocked(string path, HashSet<string> blocked)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (blocked.Contains(p)) return true;
        return false;
    }

    private static string[] GlobalRoles(string path, string role, GlobalContextData context, ModuleRegistry modules,
        IndexEntry? entry = null, DataValueContext? group = null)
    {
        bool repo = false;
        for (string? p = Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
            if (context.Repositories.Contains(p)) { repo = true; break; }
        var roles = DataRoleContext.Roles(path, "File", role == "Unknown" && repo ? [] : [role], repo, modules.StorageRoles);
        if (modules.IsEnabled("game-mods") && group?.ModificationDocumentation == true)
            roles = [.. roles.Where(r => r != "Modification").Append("ModificationDocumentation").Distinct(StringComparer.Ordinal)];
        else if (modules.IsEnabled("game-mods") && group?.ModificationPayload == true)
            roles = [.. roles.Append("Modification").Distinct(StringComparer.Ordinal)];
        if (context.DetectorFacts.TryGetValue(path, out var detector))
            roles = [.. roles.Concat(detector.Entity.Facts.Where(f => f.Property == "Role").Select(f => f.Value))
                .Where(r => r != "Unknown").Distinct(StringComparer.Ordinal)];
        if (entry != null)
            roles = [.. roles.Concat(GlobalRules(entry, context, modules).Select(r => r.Role)).Distinct(StringComparer.Ordinal)];
        return roles;
    }

    private static ProductDataRole[] GlobalRules(IndexEntry entry, GlobalContextData context, ModuleRegistry modules)
    {
        var path = entry.Path;
        if (!(context.Links.Evidence.Rules ?? []).Any(r =>
            EntityGraph.Within(path, r.Scope) && Paths.Equals(Path.GetExtension(path), r.Extension))) return [];
        bool existed = context.Observations.TryGetValue(path, out var previous);
        context.Observations[path] = entry;
        try
        {
            var report = ProductData.Project(path, context.Links.Evidence, context.Observations, context.RefreshedUtc,
                context.Blocked.ToArray(), modules.StorageRoles, out var initial);
            return report.Roles.Skip(initial).ToArray();
        }
        finally
        {
            if (existed) context.Observations[path] = previous!;
            else context.Observations.Remove(path);
        }
    }

    private static string[] GlobalSources(IndexEntry entry, StorageRoleExplanation hint, string[] roles,
        IndexedDataAssociation[] links, GlobalContextData context, ModuleRegistry modules, DataValueContext group)
    {
        var path = entry.Path;
        var sources = new List<string> { "PathRules: " + hint.Reason };
        sources.AddRange(group.Sources);
        if (roles.Any(r => r is "Modification" or "Diagnostics" or "Settings" or "CacheOrTemporaryContext"))
            sources.Add("StorageContext: folder and extension hints.");
        if (roles.Contains("ProjectContent", StringComparer.Ordinal))
            for (string? p = Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
                if (context.Repositories.Contains(p)) { sources.Add("SavedIndexMarker: " + p); break; }
        if (context.DetectorFacts.TryGetValue(path, out var detector))
            sources.AddRange(detector.Entity.Facts.Where(f => f.Property == "Role")
                .Select(f => f.Evidence.Source + ": " + f.Evidence.Reason));
        sources.AddRange(links.Select(a => a.Source));
        foreach (var rule in GlobalRules(entry, context, modules))
            sources.Add("ScopedRule: " + rule.Source + " (" + rule.Reason + ")");
        return sources.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void CheckGlobalPage(int limit, int offset)
    {
        if (limit is < 1 or > 1000 || offset < 0) throw new ArgumentOutOfRangeException(nameof(limit));
    }

    public static GlobalDataReport DiscoverData(string indexPath, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null,
        string? installationId = null, int limit = 100, int offset = 0, InstallationPassport[]? passports = null) =>
        ReadGlobal(indexPath, (h, read) => DiscoverGroups(h, read, modules, catalog, evidence, selections,
            installationId, limit, offset, passports));

    public static GlobalDataReport DiscoverData(PathIndexDocument index, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null,
        string? installationId = null, int limit = 100, int offset = 0, InstallationPassport[]? passports = null) =>
        DiscoverGroups(index, () => index.Entries.OrderBy(e => e.Path, Paths), modules, catalog, evidence, selections, installationId, limit, offset, passports);

    private sealed class GlobalBucket
    {
        public long Files, Bytes, Unknown;
        public readonly HashSet<string> Sources = [];
        public readonly HashSet<string> Roles = [];
        public readonly HashSet<IndexedDataAssociation> Links = [];
    }

    private static GlobalDataReport DiscoverGroups(PathIndexDocument header, Func<IEnumerable<IndexEntry>> read,
        ModuleRegistry modules, ProductCatalog? catalog, ProductDataEvidence? evidence, UserSelections? selections,
        string? installationId, int limit, int offset, InstallationPassport[]? passports)
    {
        CheckGlobalPage(limit, offset);
        var context = GlobalContext(header, read, modules, catalog, evidence, selections, passports);
        var groups = new Dictionary<(string Path, string Role, ObservationState State), GlobalBucket>();
        foreach (var e in read())
        {
            if (e.IsDirectory) continue;
            var links = GlobalLinks(e.Path, context).ToArray();
            if (installationId != null && !links.Any(a => a.InstallationId == installationId)) continue;
            var hint = StorageRoles.Explain(e.Path, modules.StorageRoles);
            if (hint.Role == "Executable" && !(context.DetectorFacts.TryGetValue(e.Path, out var df) && df.Entity.Facts.Any(f => f.Property == "Role" && f.Value == "PackageContent"))) continue;
            var group = GlobalGroup(e, context, modules);
            var roles = GlobalRoles(e.Path, hint.Role, context, modules, e, group);
            if (roles.All(r => r is "Unknown" or "CacheOrTemporaryContext") && links.Length == 0) continue;
            var primary = modules.IsEnabled("game-mods") && group.ModificationDocumentation ? "ModificationDocumentation" :
                hint.Role == "Unknown" ? roles.FirstOrDefault(r => r != "Unknown") ?? hint.Role : hint.Role;
            var key = (Path.GetDirectoryName(e.Path) ?? e.Path, primary, GlobalState(e, context));
            if (!groups.TryGetValue(key, out var bucket)) groups.Add(key, bucket = new());
            checked { bucket.Files++; if (e.SizeBytes is { } size) bucket.Bytes += size; else bucket.Unknown++; }
            foreach (var source in GlobalSources(e, hint, roles, links, context, modules, group)) bucket.Sources.Add(source);
            foreach (var role in roles) bucket.Roles.Add(role);
            foreach (var link in links) { bucket.Sources.Add(link.Source); bucket.Links.Add(link); }
        }
        var page = groups.OrderBy(g => g.Key.Path, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Key.Path, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Role, StringComparer.Ordinal).ThenBy(g => g.Key.State).Skip(offset).Take(limit)
            .Select(g => new GlobalDataGroup(g.Key.Path, g.Key.Role, g.Key.State, g.Value.Files, g.Value.Bytes,
                g.Value.Unknown, g.Value.Sources.Order(StringComparer.Ordinal).ToArray(), g.Value.Links.ToArray(),
                ModuleRegistry.AssessData(modules.DataValueAssessors(), g.Key.Path, "Directory", g.Value.Roles.Order(StringComparer.Ordinal).ToArray(), g.Key.State,
                    context.Groups.Explain(g.Key.Path, directory: true, historical: g.Key.State != ObservationState.Fresh)))
                { Roles = g.Value.Roles.Order(StringComparer.Ordinal).ToArray() }).ToArray();
        return new(page, groups.Count, offset, limit, header.RefreshedUtc, header.Issues, header.Topology?.Failures ?? [])
            { Roots = header.Roots, PathGaps = context.Blocked.Order(StringComparer.OrdinalIgnoreCase).ToArray() };
    }

    public static GlobalDataFiles DiscoverDataFiles(string indexPath, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null,
        string? installationId = null, string[]? picks = null, int limit = 100, int offset = 0,
        InstallationPassport[]? passports = null) =>
        ReadGlobal(indexPath, (h, read) => DiscoverFiles(h, read, modules, catalog, evidence, selections,
            installationId, picks, limit, offset, passports));

    public static GlobalDataFiles DiscoverDataFiles(PathIndexDocument index, ModuleRegistry modules,
        ProductCatalog? catalog = null, ProductDataEvidence? evidence = null, UserSelections? selections = null,
        string? installationId = null, string[]? picks = null, int limit = 100, int offset = 0,
        InstallationPassport[]? passports = null) =>
        DiscoverFiles(index, () => index.Entries.OrderBy(e => e.Path, Paths), modules, catalog, evidence, selections,
            installationId, picks, limit, offset, passports);

    private static GlobalDataFiles DiscoverFiles(PathIndexDocument header, Func<IEnumerable<IndexEntry>> read,
        ModuleRegistry modules, ProductCatalog? catalog, ProductDataEvidence? evidence, UserSelections? selections,
        string? installationId, string[]? picks, int limit, int offset, InstallationPassport[]? passports, bool all = false)
    {
        if (!all) CheckGlobalPage(limit, offset);
        var context = GlobalContext(header, read, modules, catalog, evidence, selections, passports);
        var requested = (picks ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
        foreach (var i in context.Links.Evidence.Installations) wanted.Add(i.Executable);
        foreach (var c in catalog?.Entries ?? []) wanted.Add(Path.Combine(c.Path, c.Executable));
        foreach (var l in context.Links.Evidence.Links)
        {
            wanted.Add(l.Path);
            if (l.SourcePath != null) wanted.Add(l.SourcePath);
        }
        foreach (var r in context.Links.Evidence.Rules ?? []) if (r.SourcePath != null) wanted.Add(r.SourcePath);
        foreach (var p in wanted.ToArray())
            for (var parent = Path.GetDirectoryName(p); parent != null; parent = Path.GetDirectoryName(parent)) wanted.Add(parent);
        var scoped = new List<IndexEntry>();
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<GlobalDataFile>();
        long total = 0;
        foreach (var e in read())
        {
            if (requested.Count != 0 && wanted.Contains(e.Path)) scoped.Add(e);
            if (e.IsDirectory) continue;
            var links = GlobalLinks(e.Path, context).ToArray();
            if (installationId != null && !links.Any(a => a.InstallationId == installationId)) continue;
            var hint = StorageRoles.Explain(e.Path, modules.StorageRoles);
            var group = GlobalGroup(e, context, modules);
            var roles = GlobalRoles(e.Path, hint.Role, context, modules, e, group);
            if (hint.Role == "Executable" && !roles.Contains("PackageContent") || roles.All(r => r is "Unknown" or "CacheOrTemporaryContext") &&
                links.Length == 0) continue;
            if (requested.Contains(e.Path)) selected.Add(e.Path);
            if (total >= offset && files.Count < limit)
            {
                var state = GlobalState(e, context);
                var primary = modules.IsEnabled("game-mods") && group.ModificationDocumentation ? "ModificationDocumentation" :
                    hint.Role == "Unknown" ? roles.FirstOrDefault(r => r != "Unknown") ?? hint.Role : hint.Role;
                files.Add(new(e.Path, primary, state, e.SizeBytes,
                    GlobalSources(e, hint, roles, links, context, modules, group),
                    links, ModuleRegistry.AssessData(modules.DataValueAssessors(), e.Path, "File", roles, state,
                        group)) { Roles = roles });
            }
            total++;
        }
        ResourceSelection? selection = null;
        if (requested.Count != 0)
        {
            if (selected.Count != requested.Count) throw new ArgumentException("Select only observed candidate file paths.");
            var graph = new EntityProjection(header with { Entries = scoped.ToArray(), Journal = null },
                selections ?? new([], []), catalog ?? new([], []), context.Links.Evidence, modules).Build();
            var scopedEntries = scoped.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
            var aliases = graph.Links.Where(l => l.Kind == Relation.Associated &&
                    l.Evidence.Source == "ExecutablePathAndMetadata")
                .ToDictionary(l => l.To, l => l.From, StringComparer.Ordinal);
            var ids = requested.Select(p => graph.Nodes.Values.Single(n => n.Resource is { Kind: "File" } r &&
                StringComparer.OrdinalIgnoreCase.Equals(r.Location, p)).Id).ToArray();
            selection = graph.Select(ids);
            selection = selection with { Items = [.. selection.Items.Select(item =>
            {
                var path = item.Resource!.Location;
                var associations = GlobalLinks(path, context).ToArray();
                var owners = associations.Select(a => aliases.GetValueOrDefault(a.InstallationId, a.InstallationId))
                    .Distinct(StringComparer.Ordinal).Count();
                var origin = new Evidence("GlobalData", header.RefreshedUtc, path, "CandidateOnly", "Saved index context; review required.");
                var group = GlobalGroup(scopedEntries[path], context, modules);
                var facts = GlobalRoles(path, StorageRoles.Explain(path, modules.StorageRoles).Role, context, modules,
                        scopedEntries.GetValueOrDefault(path), group)
                    .Select(role => new EntityFact("Role", role, origin))
                    .Concat(group.Sources.Select(source =>
                        new EntityFact("Context", source, origin with { Source = "GroupContext", Reason = source })))
                    .Concat(associations.Select(a => new EntityFact("Association", a.InstallationId,
                        origin with { Source = a.Source, ObservedUtc = a.ObservedUtc == default ? header.RefreshedUtc : a.ObservedUtc,
                            Status = a.Status, Reason = a.Reason })));
                return item with { Facts = [.. item.Facts.Concat(facts)], Safeguards = item.Safeguards |
                    (context.DetectorFacts.TryGetValue(path, out var detector) ? detector.Entity.Safeguards : Protection.None) |
                    (owners > 1 ? Protection.Shared : Protection.None) };
            })] };
        }
        return new(files.ToArray(), total, offset, limit, header.RefreshedUtc, header.Issues, selection)
            { Roots = header.Roots, PathGaps = context.Blocked.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
                VolumeFailures = header.Topology?.Failures ?? [] };
    }
}

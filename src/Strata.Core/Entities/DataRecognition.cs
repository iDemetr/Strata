using CORE.Indexing;
using CORE.Plugins.Monitoring;

namespace CORE.Entities;

public sealed record DataAssociation(string EntityId, Relation Kind, Evidence Evidence, string? Assessment);

public sealed record DataSuggestion(string ResourceId, string Path, long? LogicalBytes, ObservationState State,
    string[] Roles, Evidence[] Sources, string[] Uncertainty, string Recommendation)
{
    public DataAssociation[] Associations { get; init; } = [];
    public Protection Safeguards { get; init; }
    public string Kind { get; init; } = "Unknown";
}

public sealed record DataRecognitionReport(string InstallationId, DataSuggestion[] Groups,
    IndexIssue[] Gaps, MonitorGap[] HistoryGaps)
{
    public DateTimeOffset RefreshedUtc { get; init; }
    public string InstallationBinding { get; init; } = "Unverified";
    public string[] Roots { get; init; } = [];
    public string[] VolumeFailures { get; init; } = [];
    // Roles may overlap. Totals describe each role independently.
    public DataRoleGroup[] ByRole { get; init; } = [];
}

public sealed record DataRoleGroup(string Role, string[] Paths, long FreshKnownBytes, long StaleKnownBytes,
    int FreshUnknownSizes, int StaleUnknownSizes);

/// <summary>Suggests reviewable resources from a saved graph. No filesystem access or action authorization.</summary>
public static class DataRecognition
{
    public static DataRecognitionReport Suggest(EntityGraph graph, string installationId)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!graph.Nodes.TryGetValue(installationId, out var installation) || installation.TypeId != "Installation")
            throw new ArgumentException("Select an installation entity.", nameof(installationId));

        var ids = new HashSet<string>(StringComparer.Ordinal) { installationId };
        var sources = new List<Evidence>();
        // Only a unique metadata bridge joins evidence to a catalog copy. Product membership does not.
        foreach (var link in graph.Links.Where(l => l.Kind == Relation.Associated &&
                     l.Evidence.Source == "ExecutablePathAndMetadata" && (l.From == installationId || l.To == installationId)))
        {
            ids.Add(link.From);
            ids.Add(link.To);
            sources.Add(link.Evidence);
        }

        var incoming = graph.Links.Where(l => l.Kind is Relation.Ownership or Relation.Usage or Relation.Provenance)
            .ToLookup(l => l.To);
        var members = graph.Links.Where(l => l.Kind == Relation.Member).ToLookup(l => l.From);
        var parents = graph.Links.Where(l => l.Kind == Relation.Contains).ToLookup(l => l.To);
        var direct = new Dictionary<string, List<DataAssociation>>(StringComparer.Ordinal);
        var memberRoles = new Dictionary<string, List<EntityFact>>(StringComparer.Ordinal);
        void Associate(string resource, DataAssociation association)
        {
            if (!direct.TryGetValue(resource, out var list)) direct.Add(resource, list = []);
            list.Add(association);
        }
        foreach (var link in graph.Links.Where(l => ids.Contains(l.From) &&
                     l.Kind is Relation.Ownership or Relation.Usage or Relation.Provenance))
            Associate(link.To, new(link.From, link.Kind, link.Evidence, link.Assessment));
        // Detector-provided members and explicit user sets retain their own provenance.
        var subjects = graph.Links.Where(l => l.Kind == Relation.Associated && ids.Contains(l.To) &&
            graph.Nodes.TryGetValue(l.From, out var n) && n.TypeId == "DataSet").Select(l => l.From)
            .Concat(graph.Links.Where(l => l.Kind is Relation.Ownership or Relation.Usage or Relation.Provenance or Relation.Associated &&
                ids.Contains(l.From) && members.Contains(l.To)).Select(l => l.To))
            .Distinct().ToArray();
        foreach (var subject in subjects)
        {
            var subjectLinks = graph.Links.Where(l => ids.Contains(l.From) && l.To == subject &&
                l.Kind is Relation.Ownership or Relation.Usage or Relation.Provenance or Relation.Associated).ToArray();
            var pending = new Queue<(string Id, Evidence Evidence)>();
            foreach (var member in members[subject]) pending.Enqueue((member.To, member.Evidence));
            var visited = new HashSet<string>();
            while (pending.TryDequeue(out var next))
            {
                if (!visited.Add(next.Id)) continue;
                if (graph.Nodes.TryGetValue(next.Id, out var node) && node.Resource != null)
                {
                    Associate(next.Id, new(subject, Relation.Associated, next.Evidence, "CandidateOnly"));
                    foreach (var link in subjectLinks)
                        Associate(next.Id, new(link.From, link.Kind, link.Evidence, link.Assessment));
                    if (graph.Nodes.TryGetValue(subject, out var group))
                    {
                        if (!memberRoles.TryGetValue(next.Id, out var facts)) memberRoles.Add(next.Id, facts = []);
                        facts.AddRange(group.Facts.Where(f => f.Property == "Role"));
                    }
                }
                foreach (var member in members[next.Id]) pending.Enqueue((member.To, member.Evidence));
            }
        }

        var catalogInstallation = ids.Select(id => graph.Nodes[id])
            .FirstOrDefault(n => n.Facts.Any(f => f.Property == "InstallationRoot"));
        var root = catalogInstallation?.Facts.FirstOrDefault(f => f.Property == "InstallationRoot")?.Value;
        var executable = installation.Facts.FirstOrDefault(f => f.Property == "Executable")?.Value;
        var binding = (catalogInstallation ?? installation).Facts.FirstOrDefault(f => f.Property == "Binding")?.Value;
        var exclusions = ids.SelectMany(id => graph.Nodes[id].Facts.Where(f => f.Property == "ExcludedPath"))
            .Select(f => f.Value).ToArray();
        var canUseRoot = root != null && !string.Equals(Path.GetPathRoot(root), root, StringComparison.OrdinalIgnoreCase) &&
            executable != null && EntityGraph.Within(executable, root) &&
            graph.Nodes.Values.Any(n => n.Resource is { Kind: "File", State: ObservationState.Fresh } r &&
                string.Equals(r.Location, executable, StringComparison.OrdinalIgnoreCase)) &&
            (binding == null || binding is "MetadataMatchUnverified" or "CatalogRecordedUnverified");
        var competingRoots = graph.Nodes.Values.Where(n => n.TypeId == "Installation" && !ids.Contains(n.Id))
            .Select(n => (Node: n, Root: n.Facts.FirstOrDefault(f => f.Property == "InstallationRoot")?.Value,
                Exe: n.Facts.FirstOrDefault(f => f.Property == "Executable")?.Value))
            .Where(x => x.Root != null && x.Exe != null && EntityGraph.Within(x.Exe, x.Root) &&
                !string.Equals(Path.GetPathRoot(x.Root), x.Root, StringComparison.OrdinalIgnoreCase)).ToArray();
        var aliases = graph.Links.Where(l => l.Kind == Relation.Associated && l.Evidence.Source == "ExecutablePathAndMetadata")
            .ToDictionary(l => l.To, l => l.From, StringComparer.Ordinal);
        var groups = new List<DataSuggestion>();
        foreach (var node in graph.Nodes.Values.Where(n => n.Resource != null))
        {
            var resource = node.Resource!;
            if (exclusions.Any(path => EntityGraph.Within(resource.Location, path))) continue;
            if (resource.Kind == "Directory" && exclusions.Any(path => EntityGraph.Within(path, resource.Location))) continue;
            var associations = new List<DataAssociation>();
            var repositoryEvidence = new List<Evidence>();
            var safeguards = node.Safeguards;
            // Follow indexed containment only. Directory associations apply to observed descendants,
            // while every competing relationship is retained.
            var pending = new Queue<string>();
            pending.Enqueue(node.Id);
            var visited = new HashSet<string>();
            while (pending.TryDequeue(out var current))
            {
                if (!visited.Add(current)) continue;
                if (graph.Nodes.TryGetValue(current, out var ancestor) && current != node.Id)
                {
                    safeguards |= ancestor.Safeguards & (Protection.Personal | Protection.MixedOrUncertain | Protection.Shared | Protection.UserSelected);
                    repositoryEvidence.AddRange(ancestor.Facts.Where(f => f.Property == "Role" && f.Value == "Repository")
                        .Select(f => f.Evidence));
                }
                if (direct.TryGetValue(current, out var links)) associations.AddRange(links);
                foreach (var link in incoming[current])
                    if (!ids.Contains(link.From))
                        associations.Add(new(link.From, link.Kind, link.Evidence, link.Assessment));
                foreach (var parent in parents[current]) pending.Enqueue(parent.From);
            }
            if (canUseRoot && EntityGraph.Within(resource.Location, root!))
                associations.Add(new(installationId, Relation.Contains, new("InstallationContainment",
                    graph.RefreshedUtc, root!, "CandidateOnly", "Location within a recorded installation root; ownership is unproven."),
                    "CandidateOnly"));
            if (!associations.Any(a => ids.Contains(a.EntityId) || subjects.Contains(a.EntityId))) continue;
            foreach (var competing in competingRoots.Where(c => EntityGraph.Within(resource.Location, c.Root!)))
                associations.Add(new(competing.Node.Id, Relation.Contains, new("InstallationContainment",
                    graph.RefreshedUtc, competing.Root!, "CandidateOnly", "Competing recorded installation root."), "CandidateOnly"));

            var roles = node.Facts.Where(f => f.Property == "Role" && f.Value != "Unknown")
                .Select(f => f.Value).Distinct(StringComparer.Ordinal).ToList();
            var roleSources = node.Facts.Where(f => f.Property is "Role" or "Conflict").Select(f => f.Evidence).ToList();
            if (memberRoles.TryGetValue(node.Id, out var inheritedRoles))
            {
                roles = [.. roles.Concat(inheritedRoles.Select(f => f.Value)).Distinct(StringComparer.Ordinal)];
                roleSources.AddRange(inheritedRoles.Select(f => f.Evidence));
            }
            if (resource.Kind == "File" && repositoryEvidence.Count > 0 && roles.Count == 0)
            {
                roles.Add("ProjectContent");
                roleSources.AddRange(repositoryEvidence);
            }
            // Directory context is useful for file roles but never supplies ownership.
            var segments = resource.Location.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            var folders = segments.Take(Math.Max(0, segments.Length - (resource.Kind == "File" ? 1 : 0))).ToArray();
            bool Folder(params string[] names) => folders.Any(s => names.Contains(s, StringComparer.OrdinalIgnoreCase));
            if (Folder("Mods", "Modifications"))
            {
                if (!roles.Contains("Modification")) roles.Add("Modification");
                roleSources.Add(new("StorageContext", node.Origin.ObservedUtc, resource.Location, "CandidateOnly", "Modification folder context."));
            }
            if (Folder("Diagnostics", "CrashReports", "CrashDumps") && !roles.Contains("Diagnostics"))
            {
                roles.Add("Diagnostics");
                roleSources.Add(new("StorageContext", node.Origin.ObservedUtc, resource.Location, "CandidateOnly", "Diagnostic folder context."));
            }
            if ((roles.Count == 0 || roles.All(r => r is "Executable" or "Protected" or "Unknown")) &&
                !direct.ContainsKey(node.Id)) continue;
            if (roles.Count == 0) roles.Add("Unknown");
            if (resource.Kind == "Directory" && !direct.ContainsKey(node.Id) &&
                !roles.Any(r => r is "Repository" or "Modification" or "Diagnostics")) continue;
            var uncertainty = new List<string> { "Association is a candidate; ownership and value are unverified." };
            if (resource.State != ObservationState.Fresh) uncertainty.Add("Resource observation is " + resource.State + ".");
            var relatedInstallations = associations.Where(a => graph.Nodes.TryGetValue(a.EntityId, out var entity) &&
                entity.TypeId == "Installation").Select(a => aliases.GetValueOrDefault(a.EntityId, a.EntityId)).Distinct().Count();
            if (relatedInstallations > 1)
            {
                uncertainty.Add("Multiple related entities; the resource may be shared.");
                safeguards |= Protection.Shared;
            }
            if (associations.Any(a => a.Assessment != null && a.Assessment != "CandidateOnly" ||
                    a.Evidence.Status is "Conflicting" or "Stale" or "Unresolved"))
                uncertainty.Add("Relationship evidence is conflicting or incomplete.");
            if (node.Facts.Any(f => f.Property == "Conflict")) uncertainty.Add("Role evidence conflicts.");
            if (roles.Contains("Save") && roles.Any(r => r is "Cache" or "CacheOrTemporaryContext"))
                uncertainty.Add("Save and cache evidence overlap; cache context does not establish disposability.");
            var recommendation = roles.Any(r => r is "Save" or "Settings" or "Modification" or "Personal" or "Content")
                ? "Review for backup" : roles.Any(r => r is "Log" or "Diagnostics")
                    ? "Review diagnostic value" : roles.Any(r => r is "Cache" or "Temporary" or "CacheOrTemporaryContext")
                    ? "Usually reproducible; review if needed" : "Review manually";
            if (resource.State != ObservationState.Fresh) recommendation = "Review after refreshing observations";
            groups.Add(new(node.Id, resource.Location, resource.LogicalBytes, resource.State, [.. roles],
                [.. roleSources.Concat(associations.Select(a => a.Evidence)).Concat(sources).Distinct()],
                [.. uncertainty], recommendation)
            { Associations = [.. associations.Distinct()], Safeguards = safeguards, Kind = resource.Kind });
        }
        var ordered = groups.OrderBy(g => g.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var byRole = ordered.SelectMany(g => g.Roles.Select(role => (role, g))).GroupBy(x => x.role)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
            {
                var files = g.Select(x => x.g).Where(x => graph.Nodes[x.ResourceId].Resource!.Kind == "File").ToArray();
                return new DataRoleGroup(g.Key, [.. g.Select(x => x.g.Path)],
                    files.Where(x => x.State == ObservationState.Fresh).Sum(x => x.LogicalBytes ?? 0),
                    files.Where(x => x.State == ObservationState.Stale).Sum(x => x.LogicalBytes ?? 0),
                    files.Count(x => x.State == ObservationState.Fresh && x.LogicalBytes == null),
                    files.Count(x => x.State == ObservationState.Stale && x.LogicalBytes == null));
            }).ToArray();
        return new(installationId, ordered, [.. graph.Gaps], [.. graph.HistoryGaps])
        { RefreshedUtc = graph.RefreshedUtc, InstallationBinding = binding ?? "Unverified",
          Roots = [.. graph.Roots], VolumeFailures = [.. graph.VolumeFailures], ByRole = byRole };
    }

    /// <summary>Expand only the resource IDs explicitly chosen by the caller.</summary>
    public static ResourceSelection Choose(EntityGraph graph, params string[] resourceIds)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(resourceIds);
        if (resourceIds.Length == 0 || resourceIds.Any(id => !graph.Nodes.TryGetValue(id, out var n) || n.Resource == null))
            throw new ArgumentException("Choose explicit resource IDs.", nameof(resourceIds));
        return graph.Select(resourceIds);
    }
}

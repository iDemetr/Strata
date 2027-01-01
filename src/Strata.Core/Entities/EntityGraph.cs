using System.Collections.Immutable;
using CORE.Indexing;
using CORE.Plugins.Monitoring;
using CORE.Modules;

namespace CORE.Entities;

public sealed record Evidence(string Source, DateTimeOffset ObservedUtc, string Scope, string Status, string Reason);
public sealed record EntityFact(string Property, string Value, Evidence Evidence);
public enum Relation { Member, Contains, Ownership, Usage, Provenance, Associated, CopyOf }
public sealed record EntityLink(string From, Relation Kind, string To, Evidence Evidence,
    string? Binding = null, string? Assessment = null);
public enum ObservationState { Fresh, Stale, Unobserved, KindChanged }
[Flags]
public enum Protection { None = 0, Unverified = 1, Personal = 2, MixedOrUncertain = 4, Shared = 8, UserSelected = 16 }
public sealed record Resource(string Kind, string Location, long? LogicalBytes, ObservationState State)
{
    public bool Supported => Kind is "File" or "Directory";
}

public sealed record Entity(string Id, string TypeId, string Label, Evidence Origin,
    ImmutableArray<EntityFact> Facts, Resource? Resource = null)
{
    // This graph contains observations and selections only. No exclusive-owner proof or action grant.
    public Protection Safeguards { get; internal init; } = Protection.Unverified;
    public bool Protected => Safeguards != Protection.None;
}

public sealed record ResourceSelection(ImmutableArray<Entity> Subjects,
    ImmutableArray<Entity> Items, ImmutableArray<Entity> Unsupported,
    ImmutableArray<IndexIssue> Gaps, ImmutableArray<MonitorGap> HistoryGaps)
{
    public long KnownFileBytes => Items.Where(i => i.Resource!.Kind == "File").Sum(i => i.Resource!.LogicalBytes ?? 0);
    public long StaleFileBytes => Items.Where(i => i.Resource is { Kind: "File", State: ObservationState.Stale })
        .Sum(i => i.Resource!.LogicalBytes ?? 0);
    public int UnknownFileSizes => Items.Count(i => i.Resource is { Kind: "File", LogicalBytes: null });
    public bool Supported => Unsupported.IsEmpty && !Items.IsEmpty;
    public bool Incomplete => !Supported || !Gaps.IsEmpty || UnknownFileSizes != 0 ||
        Items.Any(i => i.Resource!.State != ObservationState.Fresh);
    public bool Protected => Items.Any(i => i.Protected) || !Supported;
    public ILookup<string, Entity> ByRole() =>
        Items.SelectMany(item => item.Facts.Where(f => f.Property == "Role")
            .Select(f => f.Value).Distinct().DefaultIfEmpty("Unknown").Select(role => (role, item)))
            .ToLookup(pair => pair.role, pair => pair.item);
}

public sealed class EntityGraph
{
    internal IDataValueAssessor[] DataValueAssessors { get; }
    public ImmutableDictionary<string, Entity> Nodes { get; }
    public ImmutableArray<EntityLink> Links { get; }
    public ImmutableArray<string> Roots { get; }
    public DateTimeOffset RefreshedUtc { get; }
    public ImmutableArray<IndexIssue> Gaps { get; }
    public ImmutableArray<MonitorGap> HistoryGaps { get; }
    public ImmutableArray<string> VolumeFailures { get; }
    private readonly ILookup<string, EntityLink> membership;
    private readonly ILookup<string, EntityLink> parents;
    private readonly ILookup<string, EntityLink> relationships;
    private readonly Dictionary<string, string> installationAliases;

    internal EntityGraph(IEnumerable<Entity> nodes, IEnumerable<EntityLink> links, PathIndexDocument index,
        IDataValueAssessor[] dataValueAssessors)
    {
        DataValueAssessors = dataValueAssessors;
        Nodes = nodes.ToImmutableDictionary(n => n.Id);
        Links = [.. links];
        Roots = [.. index.Roots];
        RefreshedUtc = index.RefreshedUtc;
        Gaps = [.. index.Issues];
        HistoryGaps = [.. index.MonitorGaps ?? []];
        VolumeFailures = [.. index.Topology?.Failures ?? []];
        membership = Links.Where(l => l.Kind is Relation.Member or Relation.Contains).ToLookup(l => l.From);
        parents = Links.Where(l => l.Kind == Relation.Contains).ToLookup(l => l.To);
        relationships = Links.Where(l => l.Kind is Relation.Ownership or Relation.Usage).ToLookup(l => l.To);
        installationAliases = Links.Where(l => l.Kind == Relation.Associated && l.Evidence.Source == "ExecutablePathAndMetadata")
            .ToDictionary(l => l.To, l => l.From, StringComparer.Ordinal);
    }

    private Entity WithInheritedProtection(Entity node)
    {
        var safeguards = node.Safeguards;
        var installations = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>();
        var pending = new Queue<string>();
        pending.Enqueue(node.Id);
        while (pending.TryDequeue(out var id))
        {
            if (!visited.Add(id)) continue;
            if (Nodes.TryGetValue(id, out var ancestor))
                safeguards |= ancestor.Safeguards & (Protection.Personal | Protection.MixedOrUncertain | Protection.Shared | Protection.UserSelected);
            foreach (var link in relationships[id])
                if (Nodes.TryGetValue(link.From, out var source) && source.TypeId == "Installation")
                    installations.Add(installationAliases.GetValueOrDefault(link.From, link.From));
            foreach (var parent in parents[id]) pending.Enqueue(parent.From);
        }
        if (installations.Count > 1) safeguards |= Protection.Shared;
        return node with { Safeguards = safeguards };
    }

    // Only explicit membership and physical containment expand a selection.
    public ResourceSelection Select(params string[] ids)
    {
        var seen = new HashSet<string>();
        var subjects = ids.Distinct().Select(id => Nodes[id]).ToImmutableArray();
        var pending = new Queue<string>(subjects.Select(s => s.Id));
        var items = new List<Entity>();
        var unsupported = new List<Entity>();
        while (pending.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            var node = Nodes[id];
            if (node.Resource is { } resource)
                (resource.Supported ? items : unsupported).Add(WithInheritedProtection(node));
            else if (!membership.Contains(id))
                unsupported.Add(node);
            foreach (var link in membership[id]) pending.Enqueue(link.To);
        }

        bool Relevant(string path) => items.Any(i => Within(i.Resource!.Location, path) ||
            i.Resource.Kind == "Directory" && Within(path, i.Resource.Location));
        return new(subjects, [.. items], [.. unsupported], [.. Gaps.Where(g => Relevant(g.Path))],
            [.. HistoryGaps.Where(g => Relevant(g.Root))]);
    }

    internal static bool Within(string path, string scope) =>
        string.Equals(path, scope, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}

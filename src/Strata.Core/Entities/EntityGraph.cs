using System.Collections.Immutable;
using CORE.Indexing;
using CORE.Plugins.Monitoring;

namespace CORE.Entities;

public sealed record Evidence(string Source, DateTimeOffset ObservedUtc, string Scope, string Status, string Reason);
public sealed record EntityFact(string Property, string Value, Evidence Evidence);
public enum Relation { Member, Contains, Ownership, Usage, Provenance, Associated, CopyOf }
public sealed record EntityLink(string From, Relation Kind, string To, Evidence Evidence);
public enum ObservationState { Fresh, Stale, Unobserved, KindChanged }
public sealed record Resource(string Kind, string Location, long? LogicalBytes, ObservationState State)
{
    public bool Supported => Kind is "File" or "Directory";
}

public sealed record Entity(string Id, string TypeId, string Label, Evidence Origin,
    ImmutableArray<EntityFact> Facts, Resource? Resource = null)
{
    // This graph contains observations and selections only. No exclusive-owner proof or action grant.
    public bool Protected => true;
}

public sealed record ResourceSelection(ImmutableArray<Entity> Items, ImmutableArray<Entity> Unsupported,
    ImmutableArray<IndexIssue> Gaps, ImmutableArray<MonitorGap> HistoryGaps)
{
    public long KnownFileBytes => Items.Where(i => i.Resource!.Kind == "File").Sum(i => i.Resource!.LogicalBytes ?? 0);
    public int UnknownFileSizes => Items.Count(i => i.Resource is { Kind: "File", LogicalBytes: null });
    public bool Supported => Unsupported.IsEmpty && !Items.IsEmpty;
    public bool Incomplete => !Supported || !Gaps.IsEmpty || Items.Any(i => i.Resource!.State != ObservationState.Fresh);
    public bool Protected => Items.Any(i => i.Protected) || !Supported;
}

public sealed class EntityGraph
{
    public ImmutableDictionary<string, Entity> Nodes { get; }
    public ImmutableArray<EntityLink> Links { get; }
    public ImmutableArray<string> Roots { get; }
    public DateTimeOffset RefreshedUtc { get; }
    public ImmutableArray<IndexIssue> Gaps { get; }
    public ImmutableArray<MonitorGap> HistoryGaps { get; }
    private readonly ILookup<string, EntityLink> membership;

    internal EntityGraph(IEnumerable<Entity> nodes, IEnumerable<EntityLink> links, PathIndexDocument index)
    {
        Nodes = nodes.ToImmutableDictionary(n => n.Id);
        Links = [.. links];
        Roots = [.. index.Roots];
        RefreshedUtc = index.RefreshedUtc;
        Gaps = [.. index.Issues];
        HistoryGaps = [.. index.MonitorGaps ?? []];
        membership = Links.Where(l => l.Kind is Relation.Member or Relation.Contains).ToLookup(l => l.From);
    }

    // Only explicit membership and physical containment expand a selection.
    public ResourceSelection Select(params string[] ids)
    {
        var seen = new HashSet<string>();
        var pending = new Queue<string>(ids);
        var items = new List<Entity>();
        var unsupported = new List<Entity>();
        while (pending.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            var node = Nodes[id];
            if (node.Resource is { } resource)
                (resource.Supported ? items : unsupported).Add(node);
            else if (!membership.Contains(id))
                unsupported.Add(node);
            foreach (var link in membership[id]) pending.Enqueue(link.To);
        }

        bool Relevant(string path) => items.Any(i => Within(i.Resource!.Location, path) ||
            i.Resource.Kind == "Directory" && Within(path, i.Resource.Location));
        return new([.. items], [.. unsupported], [.. Gaps.Where(g => Relevant(g.Path))],
            [.. HistoryGaps.Where(g => Relevant(g.Root))]);
    }

    internal static bool Within(string path, string scope) =>
        string.Equals(path, scope, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}

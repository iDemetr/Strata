using CORE.Entities;

namespace CORE.History;

public sealed record PassportAddon(string EntityId, string Kind, string Name, Guid[] InstallationIds,
    Evidence[] Evidence, string[] FileIds, bool Ambiguous);

// A retained name list contains no resource selection or file contents.
public sealed record PassportAddonName(string Kind, string Name, string[] Sources, bool Ambiguous);
public sealed record PassportAddonNameList(DateTimeOffset RecordedUtc, PassportAddonName[] Names);

public static class AddonPassport
{
    public static bool HostObserved(EntityGraph graph, Guid installation) =>
        graph.Nodes.TryGetValue($"copy:{installation:N}", out var host) &&
        host.Facts.Any(f => f.Property == "Binding" && f.Value is "CatalogRecordedUnverified" or "MetadataMatchUnverified");

    public static PassportAddon[] Project(EntityGraph graph, Guid installation)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var target = $"copy:{installation:N}";
        if (!graph.Nodes.ContainsKey(target)) return [];
        var excluded = graph.Nodes[target].Facts.Where(f => f.Property == "ExcludedPath").Select(f => f.Value).ToArray();
        var aliases = graph.Links.Where(l => l.Kind == Relation.Associated &&
            l.Evidence.Source == "ExecutablePathAndMetadata" && l.From == target)
            .Select(l => l.To).Append(target).ToHashSet(StringComparer.Ordinal);
        var reverseAliases = graph.Links.Where(l => l.Kind == Relation.Associated &&
            l.Evidence.Source == "ExecutablePathAndMetadata")
            .ToDictionary(l => l.To, l => l.From, StringComparer.Ordinal);
        var usage = graph.Links.Where(l => l.Kind == Relation.Usage).ToLookup(l => l.To);
        var members = graph.Links.Where(l => l.Kind is Relation.Member or Relation.Contains).ToLookup(l => l.From);
        var rows = new List<PassportAddon>();
        foreach (var node in graph.Nodes.Values.Where(n => n.TypeId is "Mod" or "Plugin" or "Extension"))
        {
            var links = usage[node.Id].ToArray();
            if (!links.Any(l => aliases.Contains(l.From))) continue;
            var ids = links.Select(l => reverseAliases.GetValueOrDefault(l.From, l.From))
                .Where(id => id.StartsWith("copy:", StringComparison.Ordinal) &&
                    Guid.TryParseExact(id[5..], "N", out _))
                .Select(id => Guid.ParseExact(id[5..], "N")).Distinct().Order().ToArray();
            var unresolved = links.Any(l => !l.From.StartsWith("copy:", StringComparison.Ordinal) &&
                !reverseAliases.ContainsKey(l.From));
            var pending = new Queue<string>(members[node.Id].Select(l => l.To));
            var seen = new HashSet<string>();
            var files = new List<string>();
            while (pending.TryDequeue(out var id))
            {
                if (!seen.Add(id) || !graph.Nodes.TryGetValue(id, out var member)) continue;
                if (member.Resource?.Kind == "File" &&
                    !excluded.Any(path => EntityGraph.Within(member.Resource.Location, path))) files.Add(id);
                foreach (var child in members[id])
                    pending.Enqueue(child.To);
            }
            rows.Add(new(node.Id, node.TypeId, node.Facts.FirstOrDefault(f => f.Property == "AddOnName")?.Value ?? node.Label,
                ids, [.. links.Select(l => l.Evidence).Append(node.Origin).Distinct()], [.. files],
                ids.Length != 1 || unresolved));
        }
        return [.. rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.EntityId, StringComparer.Ordinal)];
    }

    public static PassportAddonName[] CaptureNames(IEnumerable<PassportAddon> addons) =>
        [.. addons.Select(a => new PassportAddonName(a.Kind, a.Name,
            [.. a.Evidence.Select(e => e.Source).Distinct(StringComparer.Ordinal)], a.Ambiguous))];

    // A caller must explicitly choose each fresh file from the associated add-on candidates.
    // This creates a preview only and never opens or copies a file.
    public static ResourceSelection ChooseFiles(EntityGraph graph, Guid installation, params string[] fileIds)
    {
        var allowed = Project(graph, installation).SelectMany(a => a.FileIds).ToHashSet(StringComparer.Ordinal);
        if (!HostObserved(graph, installation) || fileIds.Length == 0 || fileIds.Any(id => !allowed.Contains(id) ||
            !graph.Nodes.TryGetValue(id, out var node) ||
            node.Resource is not { Kind: "File", State: ObservationState.Fresh }))
            throw new ArgumentException("Choose explicit fresh files from the associated add-on candidates.", nameof(fileIds));
        return DataRecognition.Choose(graph, fileIds);
    }
}

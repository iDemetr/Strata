using CORE.Entities;
using CORE.Library;
using CORE.Modules;

namespace CORE.Indexing;

internal sealed record GlobalDetectorFact(Entity Entity, EntityLink[] Links);

internal static class GlobalDetectorFacts
{
    internal static Dictionary<string, GlobalDetectorFact> Build(PathIndexDocument header,
        Func<IEnumerable<IndexEntry>> read, ModuleRegistry modules, ProductCatalog? catalog,
        ProductDataEvidence? evidence, UserSelections? selections)
    {
        var result = new Dictionary<string, GlobalDetectorFact>(StringComparer.OrdinalIgnoreCase);
        if (!modules.HasEntityDetectors) return result;
        var ids = (evidence?.Installations ?? []).Select(i => "evidence:" + i.Id)
            .Concat((catalog?.Entries ?? []).Select(c => $"copy:{c.Id:N}")).ToArray();
        var scopes = modules.GlobalRecognitionScopes(ids).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (scopes.Length == 0) return result;
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Include(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p)) required.Add(p);
        }
        foreach (var scope in scopes) Include(scope);
        foreach (var c in catalog?.Entries ?? []) Include(Path.Combine(c.Path, c.Executable));
        foreach (var i in evidence?.Installations ?? []) Include(i.Executable);
        foreach (var l in evidence?.Links ?? []) { Include(l.Path); if (l.SourcePath != null) Include(l.SourcePath); }
        foreach (var r in evidence?.Rules ?? []) if (r.SourcePath != null) Include(r.SourcePath);
        var entries = read().Where(e => required.Contains(e.Path) || scopes.Any(s => EntityGraph.Within(e.Path, s)))
            .Take(25001).ToArray();
        if (entries.Length > 25000)
            throw new InvalidOperationException("Detector observation scope exceeds the 25000 entry limit. Narrow the scope.");
        var graph = modules.BuildEntities(header with { Entries = entries, Journal = null }, selections, catalog, evidence);
        var detectorIds = graph.Nodes.Values.Where(n => n.Origin.Status == "CandidateOnly" &&
            n.Id.StartsWith("detector:", StringComparison.Ordinal)).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var memberships = graph.Links.Where(l => detectorIds.Contains(l.From) && l.Kind == Relation.Member)
            .ToLookup(l => l.To);
        var linksByGroup = graph.Links.Where(l => l.Kind is Relation.Usage or Relation.Ownership or Relation.Provenance or Relation.Associated)
            .ToLookup(l => l.To);
        foreach (var n in graph.Nodes.Values.Where(n => n.Resource != null && memberships.Contains(n.Id)))
        {
            var groups = memberships[n.Id].Select(l => l.From).ToHashSet(StringComparer.Ordinal);
            var links = groups.SelectMany(id => linksByGroup[id]).ToArray();
            var facts = groups.SelectMany(id => graph.Nodes[id].Facts.Where(f => f.Property == "Role"));
            result[n.Resource!.Location] = new(n with { Facts = [.. n.Facts.Concat(facts)] }, links);
        }
        return result;
    }
}

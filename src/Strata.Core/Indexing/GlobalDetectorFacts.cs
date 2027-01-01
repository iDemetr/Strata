using CORE.Entities;
using CORE.Library;
using CORE.Modules;

namespace CORE.Indexing;

internal sealed record GlobalDetectorFact(Entity Entity, EntityLink[] Links);

internal sealed class GlobalDetectorFactLookup
{
    private readonly SpecializedEvidence evidence;
    private readonly SpecializedDetector[] detectors;
    private readonly Entity[] hosts;
    private readonly DateTimeOffset time;
    private readonly Dictionary<string, GlobalDetectorFact> stored = new(StringComparer.OrdinalIgnoreCase);
    private string? lastPath;
    private GlobalDetectorFact? lastValue;
    internal GlobalDetectorFact this[string path] { set => stored[path] = value; }

    internal GlobalDetectorFactLookup(SpecializedEvidence evidence, SpecializedDetector[] detectors, Entity[] hosts, DateTimeOffset time)
    {
        this.evidence = evidence;
        this.detectors = detectors;
        this.hosts = hosts;
        this.time = time;
    }

    internal bool TryGetValue(string path, out GlobalDetectorFact value)
    {
        if (string.Equals(lastPath, path, StringComparison.OrdinalIgnoreCase))
        {
            value = lastValue!;
            return value != null;
        }
        lastPath = path;
        stored.TryGetValue(path, out var existing);
        var candidates = evidence.Candidates(path).Where(c => detectors.Any(d => d.Id == c.Module)).ToArray();
        if (candidates.Length == 0 && detectors.Any(d => d.Id == "game-mods") && SpecializedEvidence.WeakModification(path))
        {
            var origin = new Evidence("game-mods", time, path, "CandidateOnly", "Modification folder hint only; package identity is unverified.");
            var node = new Entity("hint", "Hint", "", origin, [new("Role", "Modification", origin)]);
            value = existing == null ? new(node, []) : new(existing.Entity with { Facts = [.. existing.Entity.Facts, .. node.Facts] }, existing.Links);
            lastValue = value;
            return true;
        }
        if (candidates.Length == 0) { lastValue = existing; value = existing!; return existing != null; }
        var facts = new List<EntityFact>();
        var links = new List<EntityLink>();
        Entity? entity = null;
        foreach (var c in candidates)
        {
            var origin = new Evidence(c.Module, time, c.Root, "CandidateOnly", c.Reason);
            var id = $"detector:{c.Module.Length}:{c.Module}:{c.Root}";
            entity ??= new(id, c.Type, c.Name, origin, []);
            if (SpecializedEvidence.MemberRole(c, path) is { } role) facts.Add(new("Role", role, origin));
            if (SpecializedEvidence.PackageContent(c, path)) facts.Add(new("Role", "PackageContent", origin));
            foreach (var host in SpecializedEvidence.Hosts(c, hosts))
                links.Add(new(host.EntityId, host.Kind, id, origin, "Detector", "CandidateOnly"));
        }
        if (existing != null)
        {
            facts.AddRange(existing.Entity.Facts);
            links.AddRange(existing.Links);
        }
        value = new((existing?.Entity ?? entity!) with { Facts = [.. facts] }, [.. links.Distinct()]);
        lastValue = value;
        return true;
    }
}

internal static class GlobalDetectorFacts
{
    internal static GlobalDetectorFactLookup Build(PathIndexDocument header,
        Func<IEnumerable<IndexEntry>> read, ModuleRegistry modules, ProductCatalog? catalog,
        ProductDataEvidence? evidence, UserSelections? selections, HashSet<string> blocked)
    {
        var specialized = modules.SpecializedDetectors();
        var context = new SpecializedEvidence();
        if (specialized.Length != 0)
        {
            var gaps = blocked;
            bool Historical(IndexEntry entry)
            {
                if (entry.Stale) return true;
                for (string? p = entry.Path; p != null; p = Path.GetDirectoryName(p))
                    if (gaps.Contains(p)) return true;
                return false;
            }
            foreach (var entry in read())
                if (!entry.IsDirectory) context.Observe(entry.Path, Historical(entry), entry.SizeBytes);
        }
        var origin = new Evidence("Index", header.RefreshedUtc, "", "CandidateOnly", "Recorded installation.");
        var hosts = (catalog?.Entries ?? []).Select(c => new Entity($"copy:{c.Id:N}", "Installation", c.DetectedName, origin,
                [new("InstallationRoot", c.Path, origin), .. c.Exclusions.Select(x => new EntityFact("ExcludedPath", x, origin))]))
            .Concat((evidence?.Installations ?? []).Select(i => new Entity("evidence:" + i.Id, "Installation", i.Id, origin,
                [new("Executable", i.Executable, origin)]))).ToArray();
        var result = new GlobalDetectorFactLookup(context, specialized, hosts, header.RefreshedUtc);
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

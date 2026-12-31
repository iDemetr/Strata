using CORE.Indexing;
using CORE.Library;
using CORE.Modules;

namespace CORE.Entities;

internal sealed class EntityProjection
{
    private readonly Dictionary<string, Entity> nodes = [];
    private readonly List<EntityLink> links = [];
    private readonly Dictionary<string, string> locations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IndexEntry> entries;
    private readonly PathIndexDocument index;
    private readonly string[] gaps;

    internal EntityProjection(PathIndexDocument index, UserSelections selections, ProductCatalog catalog,
        ProductDataEvidence evidence, ModuleRegistry modules)
    {
        selections.Validate();
        ProductCards.Validate(catalog.Products, catalog.Entries);
        ProductData.Validate(evidence);
        this.index = index;
        entries = index.Entries.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        gaps = index.Issues.Select(i => i.Path).ToArray();
        AddCatalog(catalog);
        AddSelections(selections);
        foreach (var installation in evidence.Installations)
        {
            var id = "evidence:" + installation.Id;
            var product = "product-evidence:" + installation.ProductId;
            var origin = new Evidence("ProductData", index.RefreshedUtc, installation.Executable,
                "Unverified", "Supplied installation reference");
            nodes.TryAdd(product, new(product, "Product", installation.ProductId, origin, []));
            nodes.Add(id, new(id, "Installation", installation.Id, origin, []));
            links.Add(new(id, Relation.CopyOf, product, origin));
        }
        foreach (var entry in entries.Values)
            if (!locations.ContainsKey(entry.Path))
                AddLocation(Guid.NewGuid(), entry.IsDirectory ? "Directory" : "File", entry.Path);
        foreach (var path in evidence.Links.Select(l => l.Path))
            if (!locations.ContainsKey(path)) AddLocation(Guid.NewGuid(), "Unknown", path);

        var children = entries.Values.Where(e => !e.IsDirectory && Fresh(e))
            .ToLookup(e => Path.GetDirectoryName(e.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var (path, id) in locations)
        {
            var node = nodes[id];
            if (!node.Resource!.Supported && node.Resource.Kind != "Unknown") continue;
            var report = ProductData.Project(path, evidence, entries, index.RefreshedUtc, gaps,
                modules.StorageRoles, out var pathRoleCount);
            AddReport(node, report, pathRoleCount);
            if (node.Resource is { Kind: "Directory", State: ObservationState.Fresh })
            {
                var parent = Path.GetDirectoryName(path);
                var observation = new FolderObservation(path, children[path].Select(e => Path.GetFileName(e.Path)).ToArray())
                {
                    HasParentFile = name => parent != null && entries.TryGetValue(parent, out var folder) &&
                        folder.IsDirectory && Fresh(folder) && children[parent].Any(e =>
                            string.Equals(Path.GetFileName(e.Path), name, StringComparison.OrdinalIgnoreCase))
                };
                AddFolder(node, modules.InspectFolder(observation, null));
            }
        }
    }

    private bool Fresh(IndexEntry entry) => !entry.Stale && !gaps.Any(g => EntityGraph.Within(entry.Path, g));

    private void AddLocation(Guid key, string kind, string path)
    {
        var id = $"resource:{key:N}";
        entries.TryGetValue(path, out var entry);
        var state = entry == null ? ObservationState.Unobserved :
            kind != (entry.IsDirectory ? "Directory" : "File") ? ObservationState.KindChanged :
            Fresh(entry) ? ObservationState.Fresh : ObservationState.Stale;
        var origin = new Evidence("Index", entry?.LastSeenUtc ?? index.RefreshedUtc, path,
            state.ToString(), entry == null ? "No observation" : "Indexed location");
        var size = kind == "File" && entry?.IsDirectory == false ? entry.SizeBytes : null;
        nodes.Add(id, new(id, kind, path, origin, [], new(kind, path, size, state)));
        // A replaced file must not hide an observed directory, or select its descendants.
        if (state != ObservationState.KindChanged) locations.Add(path, id);
    }

    private void AddCatalog(ProductCatalog catalog)
    {
        foreach (var card in catalog.Products)
        {
            var id = $"product:{card.Id:N}";
            var origin = new Evidence("ProductCards", index.RefreshedUtc, id, "Recorded", "Catalog group");
            nodes.Add(id, new(id, "Product", card.Name, origin, [new("Kind", card.Kind.ToString(), origin)]));
        }
        foreach (var copy in catalog.Entries)
        {
            var id = $"copy:{copy.Id:N}";
            var origin = new Evidence("Catalog", index.RefreshedUtc, id, "Recorded", "No live identity check");
            nodes.Add(id, new(id, "Installation", copy.DisplayName ?? copy.DetectedName, origin,
                [new("Executable", copy.Executable, origin), new("Sha256", copy.Sha256, origin)]));
            if (copy.ProductId is Guid product) links.Add(new(id, Relation.CopyOf, $"product:{product:N}", origin));
        }
    }

    private void AddSelections(UserSelections selections)
    {
        foreach (var location in selections.Locations)
        {
            AddLocation(location.Id, location.Kind, location.Location);
            var id = $"resource:{location.Id:N}";
            nodes[id] = nodes[id] with { Safeguards = Protection.Unverified | Protection.UserSelected };
        }
        foreach (var set in selections.Sets)
        {
            var id = $"dataset:{set.Id:N}";
            var origin = new Evidence("User", set.EditedUtc, id, "Asserted", "Explicit selection");
            nodes.Add(id, new(id, "DataSet", set.Label, origin, []));
            foreach (var member in set.Members.Distinct())
                links.Add(new(id, Relation.Member, $"resource:{member:N}", origin));
            foreach (var copy in set.CatalogCopies.Distinct())
            {
                var target = $"copy:{copy:N}";
                nodes.TryAdd(target, new(target, "Installation", target, origin with { Status = "Unresolved" }, []));
                links.Add(new(id, Relation.Associated, target, origin));
            }
        }
    }

    private void Fact(string id, string property, string value, Evidence source)
    {
        var node = nodes[id];
        nodes[id] = node with { Facts = node.Facts.Add(new(property, value, source)) };
    }

    private void AddReport(Entity node, ProductDataReport report, int pathRoleCount)
    {
        var safeguards = node.Safeguards;
        if (report.PersonalProtection) safeguards |= Protection.Personal;
        if (report.MixedOrUncertain) safeguards |= Protection.MixedOrUncertain;
        if (report.Usage.Concat(report.Ownership).Select(l => l.Evidence.InstallationId).Distinct().Count() > 1)
            safeguards |= Protection.Shared;
        nodes[node.Id] = node with { Safeguards = safeguards };
        if (report.Containment is { } c && locations.TryGetValue(c.Parent, out var parent) &&
            nodes[parent].Resource is { Kind: "Directory", State: not ObservationState.KindChanged })
            links.Add(new(parent, Relation.Contains, node.Id, new(c.Source, c.ObservedUtc, c.Scope, c.Status, c.Child)));
        foreach (var role in report.Roles.Take(pathRoleCount))
            Fact(node.Id, "Role", role.Role, node.Origin with { Source = role.Source, Reason = role.Reason });
        foreach (var assessment in report.RuleAssessments)
        {
            var rule = assessment.Rule;
            var origin = new Evidence(rule.Source, rule.ObservedUtc, rule.Scope,
                assessment.Status, $"{rule.InstallationId} {rule.Extension} {rule.SourcePath}");
            Fact(node.Id, "RuleAssessment", rule.Role, origin);
            if (assessment.Status == "CandidateOnly") Fact(node.Id, "Role", rule.Role, origin);
        }
        foreach (var relationship in report.Ownership.Concat(report.Usage).Concat(report.Provenance))
        {
            var link = relationship.Evidence;
            links.Add(new("evidence:" + link.InstallationId, Enum.Parse<Relation>(link.Kind), node.Id,
                new(link.Source, link.ObservedUtc, link.Scope, link.Status, link.SourcePath ?? link.Source),
                relationship.Binding, relationship.Assessment));
        }
    }

    private void AddFolder(Entity node, CORE.Logic.Detectors.FolderReport report)
    {
        foreach (var hint in report.Candidates)
            Fact(node.Id, "Role", hint.Role, node.Origin with
            {
                Source = hint.Detector, Status = report.Outcome, Reason = string.Join(", ", hint.Reasons)
            });
        foreach (var hint in report.PackHints)
        {
            var source = node.Origin with
            {
                Source = hint.Source, Status = "CandidateOnly", Reason = hint.RuleId + " / " + string.Join(", ", hint.Evidence)
            };
            Fact(node.Id, "Role", hint.Role, source);
            if (hint.Owner != null) Fact(node.Id, "OwnerHint", hint.Owner, source);
        }
        foreach (var conflict in report.PackConflicts)
            Fact(node.Id, "Conflict", conflict.Against, node.Origin with
            {
                Source = conflict.Source, Status = "Conflicting", Reason = conflict.RuleId + " / " + conflict.Reason
            });
    }

    internal void Contribute(string module, EntityProposal proposal, EntityGraph observations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proposal.TypeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(proposal.Key);
        var id = $"detector:{module.Length}:{module}:{proposal.Key}";
        var origin = new Evidence(module, index.RefreshedUtc, proposal.Scope, "CandidateOnly", proposal.Reason);
        var facts = proposal.Facts.Select(f => new EntityFact(f.Property, f.Value, origin));
        nodes.Add(id, new(id, proposal.TypeId, proposal.Label, origin, [.. facts]));
        foreach (var member in proposal.Members.Distinct())
        {
            if (!observations.Nodes.ContainsKey(member)) throw new InvalidDataException("Unknown entity member.");
            links.Add(new(id, Relation.Member, member, origin));
        }
    }

    internal EntityGraph Build() => new(nodes.Values, links, index);
}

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
    private readonly IDataValueAssessor[] dataValueAssessors;

    internal EntityProjection(PathIndexDocument index, UserSelections selections, ProductCatalog catalog,
        ProductDataEvidence evidence, ModuleRegistry modules)
    {
        selections.Validate();
        ProductCards.Validate(catalog.Products, catalog.Entries);
        ProductData.Validate(evidence);
        this.index = index;
        dataValueAssessors = modules.DataValueAssessors();
        entries = index.Entries.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        gaps = index.Issues.Select(i => i.Path).ToArray();
        AddCatalog(catalog);
        AddSelections(selections);
        foreach (var copy in catalog.Entries)
        {
            var exe = Path.Combine(copy.Path, copy.Executable);
            var candidates = evidence.Installations.Where(i => StringComparer.OrdinalIgnoreCase.Equals(i.Executable, exe)).ToArray();
            var status = candidates.Length == 0 ? (entries.TryGetValue(exe, out var item) && !item.IsDirectory && Fresh(item)
                ? "CatalogRecordedUnverified" : "UnavailableOrStale") : ProductData.Binding(candidates[0], entries, gaps);
            if (candidates.Length > 1 || catalog.Entries.Count(c =>
                StringComparer.OrdinalIgnoreCase.Equals(Path.Combine(c.Path, c.Executable), exe)) != 1
                ) status = "Ambiguous";
            Fact($"copy:{copy.Id:N}", "Binding", status,
                new("ProductData", index.RefreshedUtc, exe, status, "Comparison with supplied executable metadata."));
        }
        foreach (var installation in evidence.Installations)
        {
            var id = "evidence:" + installation.Id;
            var product = "product-evidence:" + installation.ProductId;
            var origin = new Evidence("ProductData", index.RefreshedUtc, installation.Executable,
                "Unverified", "Supplied installation reference");
            nodes.TryAdd(product, new(product, "Product", installation.ProductId, origin, []));
            var binding = ProductData.Binding(installation, entries, gaps);
            nodes.Add(id, new(id, "Installation", installation.Id, origin,
                [new("Executable", installation.Executable, origin), new("Binding", binding, origin)]));
            links.Add(new(id, Relation.CopyOf, product, origin));
        }
        foreach (var entry in entries.Values)
            if (!locations.ContainsKey(entry.Path))
                AddLocation(Guid.NewGuid(), entry.IsDirectory ? "Directory" : "File", entry.Path);
        foreach (var copy in catalog.Entries)
        {
            var id = $"copy:{copy.Id:N}";
            var origin = new Evidence("Catalog", index.RefreshedUtc, id, "Asserted", "Recorded folder association; identity unverified.");
            foreach (var excluded in copy.Exclusions)
                Fact(id, "ExcludedPath", excluded, origin);
            foreach (var folder in copy.Folders)
            {
                if (!locations.TryGetValue(folder.Path, out var resource) || nodes[resource].Resource?.Kind != "Directory")
                    resource = AddLocation(Guid.NewGuid(), "Directory", folder.Path);
                Fact(resource, "Role", folder.Role, origin);
                links.Add(new(id, Relation.Usage, resource, origin, "CatalogCopy", "CandidateOnly"));
            }
        }
        foreach (var path in evidence.Links.Select(l => l.Path))
            if (!locations.ContainsKey(path)) AddLocation(Guid.NewGuid(), "Unknown", path);

        // A metadata match is a bridge for suggestions only. It never merges identities.
        foreach (var installation in evidence.Installations)
        {
            var matches = catalog.Entries.Where(c => StringComparer.OrdinalIgnoreCase.Equals(
                Path.Combine(c.Path, c.Executable), installation.Executable)).ToArray();
            if (matches.Length != 1 || evidence.Installations.Count(i => StringComparer.OrdinalIgnoreCase.Equals(
                    i.Executable, installation.Executable)) != 1 ||
                ProductData.Binding(installation, entries, gaps) != "MetadataMatchUnverified") continue;
            var exe = entries[installation.Executable];
            links.Add(new($"copy:{matches[0].Id:N}", Relation.Associated, "evidence:" + installation.Id,
                new("ExecutablePathAndMetadata", exe.LastSeenUtc, installation.Executable, "Unverified",
                    "Path, size and timestamp match; executable identity is not verified.")));
        }

        var modificationHints = modules.SpecializedDetectors().Any(d => d.Id == "game-mods");
        var children = entries.Values.Where(e => !e.IsDirectory && Fresh(e))
            .ToLookup(e => Path.GetDirectoryName(e.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var (path, id) in locations)
        {
            var node = nodes[id];
            if (!node.Resource!.Supported && node.Resource.Kind != "Unknown") continue;
            var report = ProductData.Project(path, evidence, entries, index.RefreshedUtc, gaps,
                modules.StorageRoles, out var pathRoleCount);
            AddReport(node, report, pathRoleCount);
            if (node.Resource.Kind == "Unknown")
            {
                var hint = StorageRoles.Explain(path, modules.StorageRoles);
                if (hint.Role != "Unknown")
                    Fact(node.Id, "Role", hint.Role, node.Origin with
                    {
                        Source = "PathRules", Status = "Unobserved", Reason = "Path hint only: " + hint.Reason
                    });
            }
            if (node.Resource.Kind == "File")
            {
                if (modificationHints && SpecializedEvidence.WeakModification(path))
                    Fact(node.Id, "Role", "Modification", node.Origin with
                    { Source = "game-mods", Status = "CandidateOnly", Reason = "Modification folder hint only; package identity is unverified." });
                if (!report.Roles.Any(r => r.Role == "Settings") && DataRoleContext.SettingsHint(path, modules.StorageRoles))
                    Fact(node.Id, "Role", "Settings", node.Origin with
                    {
                        Source = "PathRules", Status = "CandidateOnly", Reason = "Settings name and extension; other roles may also apply."
                    });
            }
            if (node.Resource is { Kind: "Directory", State: ObservationState.Fresh })
            {
                if (entries.TryGetValue(Path.Combine(path, ".git"), out var git) && Fresh(git))
                    Fact(node.Id, "Role", "Repository", node.Origin with
                    {
                        Source = "SavedIndexMarker", Scope = path, Reason = "Observed .git entry; repository contents are not verified."
                    });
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

    private bool Fresh(IndexEntry entry) => ProductData.IsFresh(entry.Path, entries, gaps);

    private string AddLocation(Guid key, string kind, string path)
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
        if (state != ObservationState.KindChanged) locations.TryAdd(path, id);
        return id;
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
                [new("Executable", Path.Combine(copy.Path, copy.Executable), origin),
                 new("InstallationRoot", copy.Path, origin), new("Sha256", copy.Sha256, origin)]));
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
            var id = set.EntityId;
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
        foreach (var link in proposal.Links.Distinct())
        {
            if (!observations.Nodes.ContainsKey(link.EntityId) ||
                link.Kind is not (Relation.Ownership or Relation.Usage or Relation.Provenance or Relation.Associated))
                throw new InvalidDataException("Invalid entity proposal relationship.");
            links.Add(new(link.EntityId, link.Kind, id, origin, "Detector", "CandidateOnly"));
        }
        var proposalMembers = proposal.Members.ToHashSet(StringComparer.Ordinal);
        foreach (var (memberId, role) in proposal.MemberRoles)
        {
            if (!proposalMembers.Contains(memberId) || !observations.Nodes.ContainsKey(memberId))
                throw new InvalidDataException("Unknown entity proposal role member.");
            Fact(memberId, "Role", role, origin);
        }
        foreach (var member in proposal.Members.Distinct())
        {
            if (!observations.Nodes.ContainsKey(member)) throw new InvalidDataException("Unknown entity member.");
            links.Add(new(id, Relation.Member, member, origin));
        }
    }

    internal EntityGraph Build() => new(nodes.Values, links, index, dataValueAssessors);
}

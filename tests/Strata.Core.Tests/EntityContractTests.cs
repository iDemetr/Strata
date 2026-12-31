using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class EntityContractTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string Root = @"Q:\Fiction";
    private const string Cache = Root + @"\Cache";
    private const string Save = Cache + @"\slot.sav";
    private const string Settings = @"R:\Editor\settings.json";
    private static IndexEntry File(string path, long? size = 8) => new(path, false, Time, Time, false, size);
    private static PathIndexDocument Snapshot() => new(1, [Root, @"R:\Editor"],
        [new(Root, true, null, Time, false), new(Cache, true, null, Time, false, 500),
         File(Save), File(Cache + @"\empty", 0), File(Settings, null)], [], Time);
    private static Entity At(EntityGraph graph, string path) => graph.Nodes.Values.Single(n => n.Resource?.Location == path);

    private sealed class FictionalDetector() : StrataModule("fiction", "Fixture", ModuleKind.Recognition,
        "An independently named selection"), IEntityDetector
    {
        public IEnumerable<EntityProposal> Detect(EntityGraph observations)
        {
            yield return new("one", "example.future", "Cloud sketches",
                [At(observations, Cache).Id, At(observations, Save).Id, At(observations, Settings).Id],
                Root, "Fixture", ("future-option", "opaque"), ("Role", "Cache"), ("Role", "Save"));
        }
    }

    private static ResourceSelection ArchivePreview(EntityGraph graph, string id) => graph.Select(id);

    [Fact]
    public void LastDetectorWorksAcrossConsumersAndKeepsProtection()
    {
        var modules = ModuleRegistry.CreateBundled();
        var index = Snapshot();
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "example.future");
        modules.Register(new FictionalDetector());
        var graph = modules.BuildEntities(index);
        var entity = graph.Nodes.Values.Single(n => n.TypeId == "example.future");
        Assert.Contains(entity.Facts, f => f.Property == "future-option" && f.Evidence.Source == "fiction");
        Assert.Equal(2, entity.Facts.Count(f => f.Property == "Role"));
        var analysis = graph.Select(entity.Id);
        var review = modules.ReviewEntities(graph, entity.Id);
        Assert.Single(review.Suggestions);
        Assert.Contains(At(graph, Save), analysis.ByRole()["Save"]);
        Assert.Contains(At(graph, Save), analysis.ByRole()["CacheOrTemporaryContext"]);
        foreach (var selection in new[] { ArchivePreview(graph, entity.Id), analysis, review.Selection })
        {
            Assert.Contains(Assert.Single(selection.Subjects).Facts,
                f => f.Property == "future-option" && f.Value == "opaque" && f.Evidence.Source == "fiction");
            Assert.True(selection.Supported);
            Assert.Equal(4, selection.Items.Length);
            Assert.Equal(8, selection.KnownFileBytes);
            Assert.Equal(1, selection.UnknownFileSizes);
            Assert.True(selection.Protected);
            Assert.All(selection.Items, i => Assert.True(i.Protected));
            Assert.True(At(graph, Save).Safeguards.HasFlag(Protection.Personal));
            Assert.Null(selection.Items.Single(i => i.Resource!.Location == Settings).Resource!.LogicalBytes);
        }
        modules.SetEnabled(ModuleRegistry.CacheModule, false);
        Assert.Empty(modules.ReviewEntities(graph, entity.Id).Suggestions);
        modules.SetEnabled("fiction", false);
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "example.future");
    }

    [Fact]
    public void ManualSelectionsRoundTripAndDoNotFollowReplacement()
    {
        var modules = ModuleRegistry.CreateBundled();
        var copy = new CatalogEntry(Guid.NewGuid(), Root, Root + @"\Code.exe", new string('A', 64),
            "VS Code", null, null, [], false, false);
        var other = copy with { Id = Guid.NewGuid(), Path = @"R:\Editor", Executable = @"R:\Editor\Code.exe" };
        var settings = new SelectedLocation(Guid.NewGuid(), "File", Settings);
        var folder = new SelectedLocation(Guid.NewGuid(), "Directory", Cache);
        var set = new DataSet(Guid.NewGuid(), "Options", [settings.Id, folder.Id], [copy.Id], Time);
        var standalone = new DataSet(Guid.NewGuid(), "Personal", [settings.Id], [], Time);
        var user = new UserSelections([folder, settings], [set, standalone]);
        var graph = modules.BuildEntities(Snapshot(), user, new([], [copy, other]));
        Assert.Equal(2, graph.Nodes.Values.Count(n => n.TypeId == "Installation"));
        var link = graph.Links.Single(l => l.Kind == Relation.Associated);
        Assert.Equal("User", link.Evidence.Source);
        Assert.Equal(4, graph.Select(link.From, standalone.EntityId).Items.Length);
        var restored = UserSelections.Parse(user.Serialize());
        restored.Sets[0] = set with { Label = "Renamed" };
        var absent = modules.BuildEntities(Snapshot(), restored);
        Assert.Equal("Renamed", absent.Nodes[link.From].Label);
        Assert.Equal("Unresolved", absent.Nodes[link.To].Origin.Status);
        Assert.Equal(4, absent.Select(link.From).Items.Length);
        var replacement = copy with { Id = Guid.NewGuid(), Sha256 = new string('B', 64) };
        var updated = modules.BuildEntities(Snapshot(), restored, new([], [replacement]));
        Assert.Equal(link, updated.Links.Single(l => l.Kind == Relation.Associated));
        Assert.Equal("Unresolved", updated.Nodes[link.To].Origin.Status);
        Assert.Equal(At(graph, Settings).Id, At(updated, Settings).Id);
        Assert.DoesNotContain(updated.Links, l => l.To == $"copy:{replacement.Id:N}");
    }

    [Fact]
    public void UnknownResourcesAndUnavailableLocationsCannotLookComplete()
    {
        var location = new SelectedLocation(Guid.NewGuid(), "future-stream", "fiction:one");
        var set = new DataSet(Guid.NewGuid(), "Future", [location.Id], [], Time);
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(Snapshot(), new([location], [set]));
        var id = set.EntityId;
        foreach (var result in new[] { graph.Select(id), ArchivePreview(graph, id), modules.ReviewEntities(graph, id).Selection })
        {
            Assert.False(result.Supported);
            Assert.True(result.Incomplete);
            Assert.Equal("future-stream", Assert.Single(result.Unsupported).Resource!.Kind);
        }
        var index = Snapshot() with { Issues = [new(Cache, "AccessDenied"), new(@"R:\Other", "ReadFailed")] };
        var file = location with { Kind = "File", Location = Save };
        var failed = modules.BuildEntities(index, new([file], [set])).Select(id);
        Assert.Single(failed.Gaps);
        Assert.Equal(ObservationState.Stale, Assert.Single(failed.Items).Resource!.State);
        Assert.Equal(8, failed.KnownFileBytes);
        Assert.Equal(8, failed.StaleFileBytes);
        var missing = modules.BuildEntities(index with { Entries = [] }, new([file], [set])).Select(id);
        Assert.Equal(ObservationState.Unobserved, Assert.Single(missing.Items).Resource!.State);
        Assert.True(missing.Incomplete);
        var changed = modules.BuildEntities(index, new([file with { Location = Cache }], [set]));
        Assert.Equal(ObservationState.KindChanged, Assert.Single(changed.Select(id).Items).Resource!.State);
        Assert.Equal(4, changed.Select(At(changed, Root).Id).Items.Length);
    }

    [Fact]
    public void AmbiguousLocationsAndDanglingMembershipFailBeforeProjection()
    {
        var file = new SelectedLocation(Guid.NewGuid(), "File", Save);
        var duplicate = file with { Id = Guid.NewGuid(), Location = Save.ToUpperInvariant() };
        var set = new DataSet(Guid.NewGuid(), "Invalid", [duplicate.Id], [], Time);
        Assert.Throws<InvalidDataException>(() => new UserSelections([file, duplicate], [set]).Serialize());
        Assert.Throws<InvalidDataException>(() => new UserSelections([file], [set]).Serialize());
        Assert.Throws<InvalidDataException>(() => new UserSelections([file with { Location = @"Q:\A\..\B" }], []).Serialize());
    }

    [Fact]
    public void ReapplyPackToFreshObservationsOnly()
    {
        var modules = ModuleRegistry.CreateBundled();
        var index = Snapshot() with { Entries = [.. Snapshot().Entries, File(Root + @"\orbit.ini")] };
        bool Matched(PathIndexDocument snapshot) => At(modules.BuildEntities(snapshot), Cache).Facts
            .Any(f => f.Value == "FutureRole" && f.Evidence.Source == "orbit");
        Assert.False(Matched(index));
        modules.AddRecognitionPack("""
            {"id":"orbit","apiVersion":1,"rules":[{"id":"slots","folder":"Cache",
              "file":"*.sav","parentFile":"orbit.ini","role":"FutureRole","owner":"Orbit"}]}
            """);
        Assert.True(Matched(index));
        foreach (var path in new[] { Root, Root + @"\orbit.ini", Cache, Save })
            Assert.False(Matched(index with { Entries = index.Entries.Select(e =>
                e.Path == path ? e with { Stale = true } : e).ToArray() }));
        modules.SetEnabled("orbit", false);
        Assert.False(Matched(index));
    }

    [Fact]
    public void MultipleUsersAndConflictingRulesPreserveSeparateRelationships()
    {
        const string first = Root + @"\A.exe";
        const string second = Root + @"\B.exe";
        var index = Snapshot() with { Entries = [.. Snapshot().Entries, File(first), File(second)] };
        ProductDataLink Link(string id, string path, string kind) => new(path, id, kind, "Fixture", Time, Root, "Observed");
        var evidence = new ProductDataEvidence([new("a", "product", first, 8, Time), new("b", "product", second, 8, Time)],
            [Link("a", Save, "Usage"), Link("b", Save, "Usage"), Link("a", Cache, "Usage"),
             Link("b", Save, "Provenance"), Link("a", Cache, "Ownership")],
            [new("a", Cache, ".sav", "Cache", "Manifest", Time.AddHours(-1))]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, evidence: evidence);
        var save = At(graph, Save);
        Assert.True(save.Safeguards.HasFlag(Protection.Shared));
        Assert.Contains(save.Facts, f => f.Value == "Save" && f.Evidence.Source == "PathRules");
        Assert.Contains(save.Facts, f => f.Property == "Role" && f.Value == "Cache" && f.Evidence.Source == "Manifest"
            && f.Evidence.Scope == Cache && f.Evidence.ObservedUtc == Time.AddHours(-1));
        var links = graph.Links.Where(l => l.To == save.Id).ToArray();
        Assert.Equal(2, links.Count(l => l.Kind == Relation.Usage));
        Assert.Equal(2, graph.Links.Count(l => l.From == "evidence:a" && l.Kind == Relation.Usage));
        Assert.DoesNotContain(links, l => l.Kind == Relation.Ownership);
        Assert.Contains(links, l => l.Kind == Relation.Provenance);
        Assert.Contains(links, l => l.Kind == Relation.Contains);
        Assert.All(links, l => Assert.Equal(Time, l.Evidence.ObservedUtc));
    }
}

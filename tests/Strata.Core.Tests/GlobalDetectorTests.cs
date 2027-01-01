using CORE.Entities;
using CORE.Indexing;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class GlobalDetectorTests
{
    private sealed class Detector() : StrataModule("opaque-detector", "Opaque", ModuleKind.Recognition,
        "Fictional detector"), IEntityDetector
    {
        public IEnumerable<string> GlobalObservationScopes() => [@"Q:\Fiction"];
        public IEnumerable<EntityProposal> Detect(EntityGraph observations)
        {
            var file = observations.Nodes.Values.Single(n => n.Resource?.Location == @"Q:\Fiction\opaque.xyz");
            yield return new("group", "future", "Fiction", [file.Id], @"Q:\Fiction", "Fixture", ("Role", "Save"));
        }
    }

    [Fact]
    public void GlobalDiscoveryIncludesUnknownDetectorMemberAndExplicitSelection()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string path = root + @"\opaque.xyz";
        var index = new PathIndexDocument(1, [root], [new(root, true, null, time, false),
            new(path, false, time, time, false, 8)], [], time);
        var modules = ModuleRegistry.CreateBundled();
        modules.Register(new Detector());
        var result = PathIndex.DiscoverDataFiles(index, modules, picks: [path]);
        Assert.Contains("Save", Assert.Single(result.Files).Roles);
        Assert.Equal(path, Assert.Single(result.Selection!.Items).Resource!.Location);
        modules.SetEnabled("opaque-detector", false);
        Assert.Empty(PathIndex.DiscoverDataFiles(index, modules).Files);
    }
}

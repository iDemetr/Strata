using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class GlobalDataTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(20);

    private sealed class FixtureDetector(string path) : StrataModule("fixture-global", "Fixture",
        ModuleKind.Recognition, "Fictional detector"), IEntityDetector
    {
        public IEnumerable<string> GlobalObservationScopes() => [path];
        public IEnumerable<EntityProposal> Detect(EntityGraph observations)
        {
            var file = observations.Nodes.Values.Single(n => n.Resource?.Location == path);
            yield return new("group", "future.group", "Future data", [file.Id], path, "Fixture evidence",
                ("Role", "Save"));
        }
    }

    [Fact]
    public void DetectorResourcesAppearWithoutRerunningDetectorForUnrelatedPicks()
    {
        const string future = @"R:\Future\slot.xyz";
        const string other = @"R:\Other\slot.sav";
        var index = new PathIndexDocument(1, [@"R:\"],
            [new(future, false, Time, Time, false, 8), new(other, false, Time, Time, false, 4)], [], Time);
        var modules = ModuleRegistry.CreateBundled();
        modules.Register(new FixtureDetector(future));
        var result = PathIndex.DiscoverDataFiles(index, modules, picks: [other]);
        Assert.Contains("Save", Assert.Single(result.Files, f => f.Path == future).Roles);
        Assert.Equal(other, Assert.Single(result.Selection!.Items).Resource!.Location);
    }

    [Fact]
    public void ScopedRulesRequireFreshEvidenceAndStaleMarkersDoNotEstablishProjects()
    {
        const string exe = @"Q:\Apps\Nova\nova.exe";
        const string scope = @"R:\Data\Nova";
        const string file = scope + @"\slot.xyz";
        const string repo = @"R:\Work\Project";
        const string source = repo + @"\main.cs";
        const string marker = repo + @"\.git";
        const string unknownSize = scope + @"\slot.sav";
        var index = new PathIndexDocument(1, [@"Q:\", @"R:\"],
            [new(exe, false, Time, Time, false, 1), new(file, false, Time, Time, false, 3),
             new(unknownSize, false, Time, Time, false), new(marker, true, null, Time, false),
             new(source, false, Time, Time, false, 12)], [new(marker, "AccessDenied")], Time);
        var evidence = new ProductDataEvidence([new("nova", "Nova", exe, 1, Time)], [],
            [new("nova", scope, ".xyz", "Save", "Manifest", Time)]);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled(), evidence: evidence,
            picks: [file, unknownSize]);
        Assert.Contains("Save", Assert.Single(files.Files, f => f.Path == file).Roles);
        Assert.Contains(Assert.Single(files.Files, f => f.Path == file).Sources, s => s.Contains("Manifest"));
        Assert.Null(Assert.Single(files.Files, f => f.Path == unknownSize).SizeBytes);
        Assert.DoesNotContain(files.Files, f => f.Path == source && f.Roles.Contains("ProjectContent"));
        Assert.True(files.Selection!.Incomplete);

        var stale = index with { Entries = index.Entries.Select(e => e.Path == exe ? e with { Stale = true } : e).ToArray() };
        var staleFiles = PathIndex.DiscoverDataFiles(stale, ModuleRegistry.CreateBundled(), evidence: evidence);
        Assert.DoesNotContain(staleFiles.Files, f => f.Path == file && f.Roles.Contains("Save"));
    }

    [Fact]
    public void DiscoveryStreamsPastLargeUnrelatedSetAndKeepsStaleAndManualChoices()
    {
        const string game = @"Q:\Games\Nova";
        const string exe = game + @"\nova.exe";
        const string profile = @"R:\Users\Fiction\AppData\Roaming\Nova";
        const string save = profile + @"\Cache\slot.sav";
        const string old = profile + @"\old.sav";
        const string mod = profile + @"\Mods\custom.bin";
        const string other = @"R:\Elsewhere\Nova\other.sav";
        var entries = Enumerable.Range(0, 25001).Select(i =>
            new IndexEntry(@"Q:\Noise\file" + i + ".unknown", false, Time, Time, false, 1)).Concat(
            new IndexEntry[] {
                new(exe, false, Time, Time, false, 1), new(profile, true, null, Time, false),
                new(save, false, Time, Time, false, 42), new(old, false, Time, Time, true),
                new(mod, false, Time, Time, false, 7), new(other, false, Time, Time, false, 8)
            }).ToArray();
        var index = new PathIndexDocument(1, [@"Q:\", @"R:\"], entries, [new(old, "AccessDenied")], Time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules, picks: [save, old], limit: 100);
        Assert.DoesNotContain(files.Files, f => f.Path.EndsWith(".unknown", StringComparison.Ordinal));
        var found = Assert.Single(files.Files, f => f.Path == save);
        Assert.Contains("Save", found.Roles);
        Assert.Contains("CacheOrTemporaryContext", found.Roles);
        Assert.Equal(42, found.SizeBytes);
        Assert.Equal(ObservationState.Stale, Assert.Single(files.Files, f => f.Path == old).State);
        Assert.Contains("Modification", Assert.Single(files.Files, f => f.Path == mod).Roles);
        Assert.Contains(files.Selection!.Items, i => i.Resource?.Location == save);
        Assert.Contains(files.Selection.Items, i => i.Resource?.Location == old);
        Assert.True(files.Selection.Incomplete);
        var linked = PathIndex.DiscoverDataFiles(index, modules, installationId: null, limit: 1, offset: 1);
        Assert.Single(linked.Files);
        Assert.True(linked.Total > 1);
        Assert.Contains(old, files.PathGaps);
    }

    [Fact]
    public void RepositoryAndSuppliedUsageRemainIndependentAndExcludedCopiesDoNotClaim()
    {
        const string a = @"Q:\Tools\First\first.exe";
        const string b = @"Q:\Tools\Second\second.exe";
        const string repo = @"R:\Work\Project";
        const string source = repo + @"\main.cs";
        const string unrelated = @"R:\Elsewhere\Project\main.cs";
        var index = new PathIndexDocument(1, [@"Q:\", @"R:\"],
            [new(a, false, Time, Time, false, 1), new(b, false, Time, Time, false, 2),
             new(repo + @"\.git", true, null, Time, false), new(source, false, Time, Time, false, 15),
             new(unrelated, false, Time, Time, false, 15)], [], Time);
        var evidence = new ProductDataEvidence([new("a", "first", a, 1, Time), new("b", "second", b, 2, Time)],
            [new(repo, "a", "Usage", "Workspace", Time, repo, "Observed"),
             new(repo, "b", "Usage", "Workspace", Time, repo, "Conflicting")]);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled(), evidence: evidence,
            installationId: "evidence:a", picks: [source]);
        var file = Assert.Single(files.Files);
        Assert.Contains("ProjectContent", file.Roles);
        Assert.Equal(2, file.Associations.Length);
        Assert.DoesNotContain(files.Files, f => f.Path == unrelated);
        Assert.True(Assert.Single(files.Selection!.Items).Safeguards.HasFlag(Protection.Shared));
    }
}

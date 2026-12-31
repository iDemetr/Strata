using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ShortcutRankingTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Exe = Folder + @"\Orbit.exe";
    private const string Links = @"R:\FictionLinks";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static IndexEntry File(string path, IndexMetadata? metadata = null) =>
        new(path, false, Now, Now, false) { Metadata = metadata };

    private static IndexEntry Link(string name, string target) =>
        File(Links + @"\" + name + ".lnk", new(null, target, null));

    private static PathIndexDocument Index(params IndexEntry[] files) =>
        new(1, [Root, Links], [new(Root, true, null, Now, false),
            new(Folder, true, null, Now, false), new(Links, true, null, Now, false),
            File(Exe), .. files], [], Now);

    private static DiscoveryEntry Entry() => ApplicationDiscovery.Recognize(new(Folder, [new(Exe, true)]));

    private const string AliasFolder = @"S:\Fiction\Orbit";
    private const string AliasExe = AliasFolder + @"\Orbit.exe";
    private static readonly DateTimeOffset TopologyTime = Now.AddMinutes(1);

    private static PathIndexDocument MountedIndex(params IndexEntry[] files)
    {
        var index = Index(files);
        return index with
        {
            AllVolumes = true,
            Topology = new(TopologyTime, [
                new("fiction-programs", [Root, @"S:\Fiction"], Root, true, TopologyTime, null),
                new("fiction-links", [Links], Links, true, TopologyTime, null)
            ], []),
            Entries = index.Entries.Select(e => e with { LastSeenUtc = TopologyTime }).ToArray(),
            RefreshedUtc = TopologyTime
        };
    }

    private static VolumeEnumeration Mounts(bool reassigned = false, bool offline = false, bool reordered = false)
    {
        var programs = new VolumeObservation("fiction-programs", offline ? [] :
            reassigned ? [Root] : reordered ? [@"s:\fiction", @"q:\fiction"] : [Root, @"S:\Fiction"],
            !offline, reordered ? "Diagnostic changed" : null);
        var links = new VolumeObservation("fiction-links", reassigned ? [Links, @"S:\Fiction"] : [Links]);
        return new(reordered ? [links, programs] : [programs, links], reordered ? ["Diagnostic changed"] : []);
    }

    private static PathIndexDocument WithTopology(PathIndexDocument index, VolumeTopology topology) =>
        index with { Topology = topology };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnchangedMappingKeepsAliasEvidenceAcrossEnumeration(bool legacy)
    {
        var index = MountedIndex(Link("Alias", AliasExe));
        var initial = VolumeTopology.Reconcile(Mounts(), null, TopologyTime);
        if (legacy) initial = initial with { MappingChangedUtc = null };
        var next = VolumeTopology.Reconcile(Mounts(reordered: true), initial, TopologyTime.AddMinutes(1));
        index = WithTopology(index, next);
        Assert.Equal(TopologyTime, next.MappingSinceUtc);
        Assert.Equal(new[] { Links + @"\Alias.lnk" }, new IndexedFileEvidenceLookup(index).CurrentShortcuts(Exe));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnedAliasRequiresFreshObservations(bool offline)
    {
        var index = MountedIndex(Link("Alias", AliasExe));
        var initial = VolumeTopology.Reconcile(Mounts(), null, TopologyTime);
        var middle = VolumeTopology.Reconcile(Mounts(reassigned: !offline, offline: offline), initial,
            TopologyTime.AddMinutes(1));
        var returned = VolumeTopology.Reconcile(Mounts(), middle, TopologyTime.AddMinutes(2));
        Assert.Equal(TopologyTime.AddMinutes(2), returned.MappingSinceUtc);
        index = WithTopology(index, returned);
        Assert.Empty(new IndexedFileEvidenceLookup(index).CurrentShortcuts(Exe));

        foreach (var path in new[] { Exe, Links + @"\Alias.lnk" })
        {
            var partial = index with { Entries = index.Entries.Select(e => e.Path == path
                ? e with { LastSeenUtc = returned.EnumeratedUtc } : e).ToArray() };
            Assert.Empty(new IndexedFileEvidenceLookup(partial).CurrentShortcuts(Exe));
        }
        var refreshed = index with { Entries = index.Entries.Select(e => e with { LastSeenUtc = returned.EnumeratedUtc }).ToArray() };
        Assert.Single(new IndexedFileEvidenceLookup(refreshed).CurrentShortcuts(Exe));
    }

    [Fact]
    public void MountedAliasScopeAndLinksUseTheSavedCanonicalPath()
    {
        var index = MountedIndex(Link("Alias", AliasExe), Link("Direct", Exe));
        var canonical = IndexedRecognition.Recommend(index, Folder);
        var alias = IndexedRecognition.Recommend(index, AliasFolder);
        Assert.Equal(canonical.RecommendedTarget, alias.RecommendedTarget);
        Assert.Equal(canonical.Alternatives.Select(a => a.Score), alias.Alternatives.Select(a => a.Score));
        var baseline = Assert.Single(LaunchRanking.Explain(Entry()).Alternatives);
        var candidate = Assert.Single(alias.Alternatives);
        Assert.Equal(new[] { Links + @"\Alias.lnk", Links + @"\Direct.lnk" },
            new IndexedFileEvidenceLookup(index).CurrentShortcuts(Exe));
        Assert.Equal(baseline.Score + 2, candidate.Score);
        Assert.Single(candidate.Reasons, r => r.Contains("(+2)"));
        var evidence = Assert.Single(IndexedRecognition.Evidence(index, "Alias.lnk"), e => e.Path == Links + @"\Alias.lnk");
        Assert.Equal("IndexedPathMatch", evidence.Status);
        var details = string.Join("\n", evidence.Reasons);
        Assert.Contains(AliasExe, details);
        Assert.Contains(Exe, details);
        var cardIndex = index with { Entries = index.Entries.Select(e => e.Path == Exe
            ? e with { Metadata = new(new("Orbit", "Fiction", "Orbit.exe", "1.0", null), null, null) }
            : e).ToArray() };
        var card = Assert.Single(IndexedRecognition.Build(cardIndex), c => c.Path == Folder);
        Assert.Contains("CurrentShortcutReferencesExecutable", card.Reasons);
    }

    [Fact]
    public void ConflictingRawTargetsThatResolveToTheSameExecutableStayUnresolved()
    {
        var link = File(Links + @"\Conflict.lnk", new(null, null, "ShortcutConflict")
            { Conflict = new(Exe, AliasExe) });
        var index = MountedIndex(link);
        var baseline = Assert.Single(LaunchRanking.Explain(Entry()).Alternatives);
        Assert.Equal(baseline.Score, Assert.Single(IndexedRecognition.Recommend(index, Folder).Alternatives).Score);
        var evidence = IndexedRecognition.Evidence(index, "Conflict.lnk");
        Assert.Equal("ShortcutConflict", Assert.Single(evidence, e => e.Path == link.Path).Status);
        Assert.Single(Assert.Single(evidence, e => e.Path == Exe).Reasons, r => r.Contains("Conflicting shortcut"));
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("staleTarget")]
    [InlineData("blockedAlias")]
    [InlineData("oldLink")]
    [InlineData("oldTarget")]
    public void UnreliableAliasObservationsCannotCorroborate(string kind)
    {
        var index = MountedIndex(Link("Alias", AliasExe));
        index = kind switch
        {
            "offline" => index with { Topology = index.Topology! with
                { Volumes = index.Topology.Volumes.Select(v => v.Identity == "fiction-programs"
                    ? v with { Available = false } : v).ToArray() } },
            "blockedAlias" => index with { Issues = [new(@"S:\Fiction", "Unavailable")] },
            _ => index with { Entries = index.Entries.Select(e =>
                (kind == "staleTarget" || kind == "oldTarget") && e.Path == Exe
                    ? kind == "staleTarget" ? e with { Stale = true } : e with { LastSeenUtc = Now }
                    : kind == "oldLink" && e.Path == Links + @"\Alias.lnk"
                        ? e with { LastSeenUtc = Now } : e).ToArray() }
        };
        Assert.Empty(new IndexedFileEvidenceLookup(index).CurrentShortcuts(Exe));
        if (kind is "offline" or "staleTarget")
        {
            Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(index, AliasFolder));
            return;
        }
        var baseline = Assert.Single(LaunchRanking.Explain(Entry()).Alternatives);
        Assert.Equal(baseline.Score, Assert.Single(IndexedRecognition.Recommend(index, Folder).Alternatives).Score);
    }

    [Fact]
    public void BlockedIntermediateMountCannotCorroborateOrRecommendThroughAlias()
    {
        const string middle = @"T:\Bridge";
        const string rawFolder = @"U:\Bridge\Mounted\Orbit";
        var index = MountedIndex(Link("Nested", rawFolder + @"\Orbit.exe"));
        index = index with
        {
            Roots = [Root, Links, middle],
            Topology = new(TopologyTime, [
                new("fiction-programs", [Root, middle + @"\Mounted"], Root, true, TopologyTime, null),
                new("fiction-links", [Links], Links, true, TopologyTime, null),
                new("bridge", [middle, @"U:\Bridge"], middle, true, TopologyTime, null)
            ], []),
            Entries = [.. index.Entries, new(middle, true, null, TopologyTime, false)]
        };
        Assert.Single(new IndexedFileEvidenceLookup(index).CurrentShortcuts(Exe));
        Assert.Equal(Exe, IndexedRecognition.Recommend(index, rawFolder).RecommendedTarget);

        var blocked = index with { Issues = [new(middle, "AccessDenied")] };
        Assert.Empty(new IndexedFileEvidenceLookup(blocked).CurrentShortcuts(Exe));
        Assert.Equal("TargetStaleOrIncomplete", Assert.Single(IndexedRecognition.Evidence(blocked, "Nested.lnk"),
            e => e.Path == Links + @"\Nested.lnk").Status);
        Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(blocked, rawFolder));
        var batch = IndexedRecognition.RecommendAll(blocked, [rawFolder]);
        Assert.NotNull(Assert.Single(batch, r => r.Folder == rawFolder).Blocked);
        var direct = Assert.Single(batch, r => r.Folder == Folder).Recommendation;
        Assert.Equal(Exe, direct!.RecommendedTarget);
        Assert.Equal(Assert.Single(LaunchRanking.Explain(Entry()).Alternatives).Score,
            Assert.Single(direct.Alternatives).Score);
    }

    [Fact]
    public void SeparateRootDirectLinksAddOnlyTwoPoints()
    {
        var baseline = LaunchRanking.Explain(Entry());
        var result = IndexedRecognition.Recommend(Index(Link("One", Exe), Link("Two", Exe)), Folder);
        Assert.Equal(Exe, result.RecommendedTarget);
        Assert.Equal(baseline.PrincipalProcess, result.PrincipalProcess);
        Assert.Equal(baseline.Alternatives[0].Score + 2, Assert.Single(result.Alternatives).Score);
        Assert.Single(result.Alternatives[0].Reasons, r => r.Contains("(+2)"));
    }

    [Fact]
    public void PeAndShortcutCorroborationEachApplyOnce()
    {
        var index = Index(Link("One", Exe), Link("Two", Exe));
        index = index with { Entries = index.Entries.Select(e => e.Path == Exe
            ? e with { Metadata = new(new("Orbit", null, "Orbit.exe", null, null), null, null) }
            : e).ToArray() };
        var baseline = Assert.Single(LaunchRanking.Explain(Entry()).Alternatives);
        var candidate = Assert.Single(IndexedRecognition.Recommend(index, Folder).Alternatives);
        Assert.Equal(baseline.Score + 6, candidate.Score);
        Assert.Single(candidate.Reasons, r => r.Contains("(+4)"));
        Assert.Single(candidate.Reasons, r => r.Contains("(+2)"));
    }

    [Theory]
    [InlineData("misleading")]
    [InlineData("stale")]
    [InlineData("unavailable")]
    [InlineData("conflict")]
    [InlineData("invalid")]
    [InlineData("blocked")]
    public void UnreliableLinksCannotCorroborate(string kind)
    {
        var link = Link("Orbit", Exe);
        link = kind switch
        {
            "misleading" => Link("Orbit", Folder + @"\Other.exe"),
            "stale" => link with { Stale = true },
            "unavailable" => link with { Metadata = new(null, null, "ShortcutUnavailable") },
            "conflict" => link with { Metadata = new(null, null, "ShortcutConflict")
                { Conflict = new(Exe, Folder + @"\Other.exe") } },
            "invalid" => link with { Metadata = new(null, Exe, "ShortcutUnavailable") },
            _ => link
        };
        var index = Index(link);
        if (kind == "blocked") index = index with { Issues = [new(Links, "Unavailable")] };
        var baseline = LaunchRanking.Explain(Entry());
        var result = IndexedRecognition.Recommend(index, Folder);
        Assert.Equal(baseline.Alternatives[0].Score, Assert.Single(result.Alternatives).Score);
    }

    [Fact]
    public void MixedConflictDoesNotInvalidateIndependentDirectLink()
    {
        var conflict = File(Links + @"\Conflict.lnk", new(null, null, "ShortcutConflict")
            { Conflict = new(Exe, Folder + @"\Other.exe") });
        var result = IndexedRecognition.Recommend(Index(conflict, Link("Direct", Exe)), Folder);
        Assert.Contains(Assert.Single(result.Alternatives).Reasons, r => r.Contains("(+2)"));
    }

    [Fact]
    public void TiesAndHigherScoresArePreserved()
    {
        var entry = Entry();
        var first = new RankedExecutable(Exe, ExecutableRole.MainCandidate, "Application", 100, []);
        var second = first with { Path = Folder + @"\Other.exe" };
        var baseline = LaunchRanking.Complete(LaunchRanking.Order([first, second]), Exe);
        var lookup = new IndexedFileEvidenceLookup(Index(Link("Direct", Exe)));
        var tied = ShortcutRanking.Apply(entry, baseline, baseline, lookup);
        Assert.True(tied.Tied);
        Assert.Null(tied.RecommendedTarget);
        Assert.Equal(Exe, tied.PrincipalProcess);
        Assert.All(tied.Alternatives, a => Assert.Equal(100, a.Score));

        var higher = second with { Score = 102 };
        baseline = LaunchRanking.Complete(LaunchRanking.Order([first, higher]), Exe);
        var result = ShortcutRanking.Apply(entry, baseline, baseline, lookup);
        Assert.Equal(higher.Path, result.RecommendedTarget);
        Assert.Equal(100, result.Alternatives.Single(a => a.Path == Exe).Score);
    }

    [Theory]
    [InlineData("Maintenance")]
    [InlineData("Service")]
    [InlineData("Support")]
    [InlineData("Utility")]
    [InlineData("Unresolved")]
    public void TechnicalContextsCannotBePromoted(string context)
    {
        var option = new RankedExecutable(Exe, ExecutableRole.PossibleProduct, context, 100, []);
        var baseline = LaunchRanking.Complete([option], null);
        var result = ShortcutRanking.Apply(Entry(), baseline, baseline,
            new IndexedFileEvidenceLookup(Index(Link("Direct", Exe))));
        Assert.Equal(100, Assert.Single(result.Alternatives).Score);
    }
}

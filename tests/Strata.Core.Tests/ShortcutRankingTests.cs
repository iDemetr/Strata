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

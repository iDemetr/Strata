using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PeRankingIntegrationTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Exe = Folder + @"\Orbit.exe";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly ExecutableMetadata Pe = new("Orbit", null, "Orbit.exe", null, null);

    private static DiscoveryEntry Observation(params string[] files) =>
        ApplicationDiscovery.Recognize(new(Folder, files.Select(p => new CandidateFile(p, true)).ToArray()));

    private static PathIndexDocument Index(params IndexEntry[] files) =>
        new(1, [Root], [new(Root, true, null, Now, false), new(Folder, true, null, Now, false), .. files], [], Now);

    private static IndexEntry File(string path, IndexMetadata? metadata = null) =>
        new(path, false, Now, Now, false) { Metadata = metadata };

    [Theory]
    [InlineData("OrbitDrive.exe", true)]
    [InlineData("Other.exe", false)]
    public void DistinctiveTrailingStemRequiresMatchingOriginalFilename(string original, bool recovered)
    {
        const string folder = Root + @"\StellarOrbitDrive";
        const string exe = folder + @"\OrbitDrive64.exe";
        const string uninstall = folder + @"\unins000.exe";
        var entry = ApplicationDiscovery.Recognize(new(folder, [new(exe, true), new(uninstall, true)]));
        var pe = new ExecutableMetadata("StellarOrbitDrive", null, original, null, null);
        var baseline = LaunchRanking.Explain(entry);
        var live = ExecutableMetadata.ExplainWithVersions(entry, path => path == exe ? pe : new(null, null, null, null, null));
        var index = new PathIndexDocument(1, [Root], [new(Root, true, null, Now, false),
            new(folder, true, null, Now, false), File(exe, new(pe, null, null)), File(uninstall)], [], Now);
        var offline = IndexedRecognition.Recommend(index, folder);
        Assert.Null(baseline.RecommendedTarget);
        Assert.Equal(recovered ? exe : null, live.RecommendedTarget);
        Assert.Equal(live.RecommendedTarget, offline.RecommendedTarget);
        Assert.Null(live.PrincipalProcess);
        Assert.Null(offline.PrincipalProcess);
        Assert.Equal(live.Alternatives.Select(a => a.Score), offline.Alternatives.Select(a => a.Score));
        Assert.Equal(recovered ? 10 : 0, live.Alternatives.Single(a => a.Path == exe).Score);
        Assert.Equal(0, live.Alternatives.Single(a => a.Path == uninstall).Score);
    }

    [Fact]
    public void LiveAndOfflineUseTheSamePeScoreWithoutReadingTwice()
    {
        var entry = Observation(Exe);
        var baseline = LaunchRanking.Explain(entry);
        var reads = 0;
        var live = ExecutableMetadata.ExplainWithVersions(entry, path =>
        {
            Assert.Equal(Exe, path);
            reads++;
            return Pe;
        });
        var offline = IndexedRecognition.Recommend(Index(File(Exe, new(Pe, null, null))), Folder);
        Assert.Equal(1, reads);
        Assert.True(Assert.Single(live.Alternatives).Score > Assert.Single(baseline.Alternatives).Score);
        Assert.Equal(live.Alternatives[0].Score, Assert.Single(offline.Alternatives).Score);
        Assert.Equal(live.RecommendedTarget, offline.RecommendedTarget);
        Assert.Contains(live.Alternatives[0].Reasons, r => r.Contains("PE version resource"));
        Assert.Contains(offline.Alternatives[0].Reasons, r => r.Contains("PE version resource"));
    }

    [Fact]
    public void MissingAndUnavailablePeLeaveTheBaselineUnchanged()
    {
        var entry = Observation(Exe);
        var baseline = LaunchRanking.Explain(entry);
        var live = ExecutableMetadata.ExplainWithVersions(entry, _ => throw new UnauthorizedAccessException());
        var offline = IndexedRecognition.Recommend(Index(File(Exe, new(null, null, "PeUnavailable"))), Folder);
        Assert.Equal(baseline.Alternatives[0].Score, live.Alternatives[0].Score);
        Assert.Equal(baseline.Alternatives[0].Score, offline.Alternatives[0].Score);
        Assert.Contains("PE version resource unavailable.", live.Alternatives[0].Reasons);
        Assert.Contains("Metadata unavailable: PeUnavailable", offline.Alternatives[0].Reasons);
        var missing = IndexedRecognition.Recommend(Index(File(Exe)), Folder);
        Assert.Equal(baseline.Alternatives[0].Score, missing.Alternatives[0].Score);
    }

    [Fact]
    public void InvalidOrStalePeCannotEnterTheRanking()
    {
        var invalid = new ExecutableMetadata("Orbit\nInjected", null, "Orbit.exe", null, null);
        var invalidIndex = Index(File(Exe, new(invalid, null, null)));
        Assert.Null(new IndexedFileEvidenceLookup(invalidIndex).CurrentPe(Exe));
        var staleIndex = Index(File(Exe, new(Pe, null, null)) with { Stale = true });
        Assert.Null(new IndexedFileEvidenceLookup(staleIndex).CurrentPe(Exe));
        var blockedIndex = Index(File(Exe, new(Pe, null, null))) with { Issues = [new(Folder, "AccessDenied")] };
        Assert.Null(new IndexedFileEvidenceLookup(blockedIndex).CurrentPe(Exe));
        Assert.Equal(LaunchRanking.Explain(Observation(Exe)).Alternatives[0].Score,
            Assert.Single(IndexedRecognition.Recommend(invalidIndex, Folder).Alternatives).Score);
    }

    [Fact]
    public void EqualEvidenceRemainsATieAndReaderIsCalledOncePerFile()
    {
        var first = Folder + @"\Orbit64.exe";
        var second = Folder + @"\Orbit86.exe";
        var reads = new List<string>();
        var live = ExecutableMetadata.ExplainWithVersions(Observation(first, second), path =>
        {
            reads.Add(path);
            return new("Orbit", null, null, null, null);
        });
        var offline = IndexedRecognition.Recommend(Index(
            File(first, new(new("Orbit", null, null, null, null), null, null)),
            File(second, new(new("Orbit", null, null, null, null), null, null))), Folder);
        Assert.Equal(2, reads.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(2, reads.Count);
        Assert.True(live.Tied);
        Assert.True(offline.Tied);
        Assert.Null(live.RecommendedTarget);
        Assert.Null(offline.RecommendedTarget);
        Assert.Equal(live.Alternatives.Select(a => a.Score), offline.Alternatives.Select(a => a.Score));
    }
}

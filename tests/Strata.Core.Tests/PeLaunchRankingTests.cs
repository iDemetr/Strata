using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PeLaunchRankingTests
{
    // Fictional observations only. No path is opened or resolved.
    private static DiscoveryEntry Entry(string product, params string[] files)
    {
        var root = Path.Combine(@"Q:\Fiction", product);
        return new(root, product, TypeEntity.Application, DiscoveryStatus.FolderRunnable,
            null, [], [], false)
        {
            Disposition = DiscoveryDisposition.Product,
            ExecutableHypotheses = files.Select(file => new ExecutableHypothesis(
                Path.Combine(root, file), ExecutableRole.PossibleProduct, "", [])).ToArray()
        };
    }

    private static ExecutableMetadata Pe(string? product, string? original) =>
        new(product, "Publisher", original, "1.0", "1.0");

    private static LaunchRecommendation Rank(DiscoveryEntry entry,
        params (string File, ExecutableMetadata Pe)[] fields) =>
        PeLaunchRanking.Apply(entry, LaunchRanking.Explain(entry), fields.ToDictionary(
            pair => Path.Combine(entry.Path, pair.File), pair => pair.Pe, StringComparer.Ordinal));

    [Fact]
    public void CorroborationBoostsWithinBandWithoutChangingPrincipalOrRole()
    {
        var entry = Entry("Orbit Drive", "OrbitDrive.exe", "OrbitDrive64.exe");
        var baseline = LaunchRanking.Explain(entry);
        var result = Rank(entry, ("OrbitDrive.exe", Pe("Orbit-Drive", "OrbitDrive.exe")),
            ("OrbitDrive64.exe", Pe("Orbit Drive", "OrbitDrive.exe")));
        Assert.Equal(Path.Combine(entry.Path, "OrbitDrive.exe"), result.RecommendedTarget);
        Assert.Equal(baseline.PrincipalProcess, result.PrincipalProcess);
        Assert.Equal(baseline.Alternatives.Select(a => a.Role), result.Alternatives.Select(a => a.Role));
        Assert.All(result.Alternatives, a => Assert.Contains(a.Reasons, r => r.Contains("(+4)")));
        Assert.True(result.Alternatives[0].Score > result.Alternatives[1].Score);
    }

    [Fact]
    public void MissingMetadataCannotBreakLeadingTieAndOrderIsStable()
    {
        var entry = Entry("Orbit", @"ui\Orbit.exe", @"bin\Orbit.exe");
        var result = Rank(entry, (@"ui\Orbit.exe", Pe("Orbit", "Orbit.exe")));
        Assert.True(result.Tied);
        Assert.Null(result.RecommendedTarget);
        Assert.Equal(result.Alternatives[0].Score, result.Alternatives[1].Score);
        var reverse = Rank(entry with { ExecutableHypotheses = entry.ExecutableHypotheses.Reverse().ToArray() },
            (@"ui\Orbit.exe", Pe("Orbit", "Orbit.exe")));
        Assert.Equal(result.Alternatives.Select(a => a.Path), reverse.Alternatives.Select(a => a.Path));
    }

    [Fact]
    public void ArchitectureVariantsRemainTiedWithOnlyOneMatchingResource()
    {
        var entry = Entry("Orbit", "Orbit64.exe", "Orbit86.exe");
        var result = Rank(entry, ("Orbit64.exe", Pe("Orbit", "Orbit.exe")));
        Assert.True(result.Tied);
        Assert.Null(result.RecommendedTarget);
        Assert.All(result.Alternatives, a => Assert.DoesNotContain(a.Reasons, r => r.Contains("(+4)")));
    }

    [Theory]
    [InlineData("Orbit64.exe", "Orbit.exe", true)]
    [InlineData("Orbit.exe", "Orbit64.exe", true)]
    [InlineData("Orbit64.exe", "Orbit64.exe", true)]
    [InlineData("Orbit64.exe", "Orbit86.exe", false)]
    [InlineData("OrbitARM64.exe", "OrbitX64.exe", false)]
    public void OriginalFilenameMustMatchOrHaveOnlyOneArchitectureSuffix(
        string file, string original, bool corroborates)
    {
        var result = Rank(Entry("Orbit", file), (file, Pe("Orbit", original)));
        var candidate = Assert.Single(result.Alternatives);
        Assert.Equal(corroborates, candidate.Reasons.Any(r => r.Contains("(+4)")));
    }

    [Theory]
    [InlineData("Vendor OrbitDrive", "OrbitDrive.exe", "OrbitDrive.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfo64.exe", "DiskInfo.exe")]
    public void DistinctiveTrailingStemCanRecoverOnlyTheLowTier(string product, string file, string original)
    {
        var entry = Entry(product, file);
        var baseline = LaunchRanking.Explain(entry);
        Assert.Null(baseline.RecommendedTarget);
        var result = Rank(entry, (file, Pe(product, original)));
        Assert.Equal(Path.Combine(entry.Path, file), result.RecommendedTarget);
        Assert.Null(result.PrincipalProcess);
        var candidate = Assert.Single(result.Alternatives);
        Assert.Equal(10, candidate.Score);
        Assert.Equal(ExecutableRole.PossibleProduct, candidate.Role);
        Assert.Contains(candidate.Reasons, r => r.Contains("(+10)"));
    }

    [Theory]
    [InlineData("CrystalDiskInfo", "DiskInfo64.exe", "Other", "DiskInfo.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfo64.exe", "CrystalDiskInfo", "Other.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfo64.exe", "CrystalDiskInfo", @"dir\DiskInfo.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfo64.exe", "CrystalDiskInfo", "DiskInfo.dll")]
    [InlineData("CrystalDiskInfo", "Info.exe", "CrystalDiskInfo", "Info.exe")]
    [InlineData("CrystalDiskInfo", @"tools\DiskInfo.exe", "CrystalDiskInfo", "DiskInfo.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfoService.exe", "CrystalDiskInfo", "DiskInfoService.exe")]
    [InlineData("CrystalDiskInfo", "DiskInfoCLI.exe", "CrystalDiskInfo", "DiskInfoCLI.exe")]
    public void WeakOrTechnicalEvidenceDoesNotRecover(string product, string file, string peProduct, string original)
    {
        var result = Rank(Entry(product, file), (file, Pe(peProduct, original)));
        Assert.Null(result.RecommendedTarget);
        Assert.All(result.Alternatives, a => Assert.Equal(0, a.Score));
    }

    [Fact]
    public void CaseCollisionsAndPublisherVersionAloneDoNotCorroborate()
    {
        var entry = Entry("CrystalDiskInfo", "DiskInfo.exe");
        var path = Path.Combine(entry.Path, "DiskInfo.exe");
        var fields = new Dictionary<string, ExecutableMetadata>(StringComparer.Ordinal)
        {
            [path] = Pe("CrystalDiskInfo", "DiskInfo.exe"),
            [path.ToUpperInvariant()] = Pe("CrystalDiskInfo", "DiskInfo.exe")
        };
        Assert.Null(PeLaunchRanking.Apply(entry, LaunchRanking.Explain(entry), fields).RecommendedTarget);
        Assert.Null(Rank(entry, ("DiskInfo.exe", new(null, "CrystalDiskInfo", null, "1", "1"))).RecommendedTarget);
    }

    [Fact]
    public void RecoveryCannotPromoteMaintenanceComponentsOrPackages()
    {
        var entry = Entry("CrystalDiskInfo", "DiskInfo.exe");
        var hypothesis = Assert.Single(entry.ExecutableHypotheses);
        foreach (var role in new[] { ExecutableRole.Maintenance, ExecutableRole.PossibleComponent, ExecutableRole.ReleaseCandidate })
        {
            var changed = entry with { ExecutableHypotheses = [hypothesis with { Role = role }] };
            Assert.Null(Rank(changed, ("DiskInfo.exe", Pe(entry.Name, "DiskInfo.exe"))).RecommendedTarget);
        }
        Assert.Null(Rank(entry with { Disposition = DiscoveryDisposition.Package },
            ("DiskInfo.exe", Pe(entry.Name, "DiskInfo.exe"))).RecommendedTarget);
    }
}

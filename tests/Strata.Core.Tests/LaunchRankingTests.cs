using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class LaunchRankingTests
{
    // Strings only. Recognize consumes observations without enumerating the fictional drive.
    private static DiscoveryEntry Observe(string product, params string[] files)
    {
        var root = Path.Combine(@"Q:\Fiction", product);
        return ApplicationDiscovery.Recognize(new CandidateFolder(root, files.Select(file =>
            new CandidateFile(Path.Combine(root, file), Path.GetDirectoryName(file) is "" or "bin")).ToArray()));
    }

    [Fact]
    public void NormalizedRootWinsWithoutResolvingDiscoveryOrDiscardingPeers()
    {
        var entry = Observe("Sky Forge", "Sky-Forge.exe", "SkyForge64.exe", "SkyForgeLauncher.exe",
            "SkyForge86.exe", "SkyForgeX86.exe", "SkyForgex64.exe", "SkyForge2027.exe", "Uninstall Sky Forge.exe",
            "SkyForgeRenderer.exe", "SkyForgeService.exe", @"bin\SkyForge.exe", @"ui\SkyForge.exe");
        var review = LaunchRanking.Explain(entry);
        Assert.Equal(Path.Combine(entry.Path, "Sky-Forge.exe"), review.RecommendedTarget);
        Assert.Equal(Path.Combine(entry.Path, "SkyForgeService.exe"), review.PrincipalProcess);
        Assert.Null(entry.MainExecutable);
        Assert.True(entry.Ambiguous);
        Assert.Equal(12, review.Alternatives.Length);
        Assert.All(review.Alternatives, a =>
        {
            var original = Assert.Single(entry.ExecutableHypotheses, h => h.Path == a.Path);
            Assert.Equal(original.Role, a.Role);
            Assert.All(original.Evidence, reason => Assert.Contains(reason, a.Reasons));
            Assert.True(a.Reasons.Length > original.Evidence.Length);
        });
        Assert.Equal(5, review.Alternatives.Count(a => a.Score == 201));
        Assert.DoesNotContain(review.Alternatives.Single(a => a.Path.EndsWith("2027.exe")).Reasons,
            r => r.Contains("architecture"));
        Assert.All(review.Alternatives.Where(a => a.Context is "Service" or "Support" or "Maintenance"),
            a => Assert.Equal(0, a.Score));
    }

    [Fact]
    public void BinAndUiTieEvenWithRootHelpersAndAStableFirstPath()
    {
        string[] names = ["Broker.exe", "SuiteTray.exe", "Guardian.exe", @"ui\Suite.exe", @"bin\Suite.exe"];
        var entry = Observe("Suite", names);
        var review = LaunchRanking.Explain(entry);
        Assert.True(review.Tied);
        Assert.Null(review.RecommendedTarget);
        Assert.Null(review.PrincipalProcess);
        Assert.Equal(Path.Combine(entry.Path, @"bin\Suite.exe"), review.Alternatives[0].Path);
        Assert.Equal(review.Alternatives.Select(a => a.Path),
            LaunchRanking.Explain(entry with { ExecutableHypotheses = entry.ExecutableHypotheses.Reverse().ToArray() })
                .Alternatives.Select(a => a.Path));
        Assert.Null(LaunchRanking.Explain(Observe("Suite", names[..3])).RecommendedTarget);
    }

    [Fact]
    public void ProductNamedUninstallerRetainsArchitectureAlternativeAndPeerMaintenance()
    {
        var entry = Observe("Example Uninstaller Portable", "ExampleUninstaller.exe",
            @"win-x64\ExampleUninstaller.exe", "Peer.exe", "Uninstall Peer.exe");
        var review = LaunchRanking.Explain(entry);
        Assert.Equal(Path.Combine(entry.Path, "ExampleUninstaller.exe"), review.RecommendedTarget);
        Assert.Equal(2, review.Alternatives.Count(a => a.Score > 0));
        Assert.Equal("Uninstall Peer.exe", Path.GetFileName(Assert.Single(review.Alternatives,
            a => a.Role == ExecutableRole.Maintenance).Path));
    }

    [Theory]
    [InlineData("Writer", "WriterMagenta.exe", "WriterCrashHandler.exe")]
    [InlineData("Publisher Space", "SpaceClient.exe", "SpaceClientService.exe", "SpaceClientRenderer.exe")]
    [InlineData("Star Voyage", "StarVoyage.exe", "Bootstrap.exe", "StarVoyageModTest.exe", "StarVoyageServer.exe",
        "StarVoyageServerX64.exe", "StarVoyageRenderer64.exe", "StarVoyageServiceX86.exe")]
    [InlineData("Archive", "ArchiveUI.exe", "ArchiveCLI.exe", "ArchiveCmd.exe")]
    [InlineData("Shell", "ShellClient.exe", "ShellCLI.exe", @"Archive\Archive.exe")]
    [InlineData("Suite", @"bin\Suite.exe", "Unrelated.exe", "SuiteBroker.exe")]
    [InlineData("Orbit", "OrbitLauncher.exe", "OrbitHelper.exe")]
    public void NamedCandidateBeatsUtilities(string product, string expected, params string[] utilities)
    {
        var entry = Observe(product, [expected, .. utilities]);
        var review = LaunchRanking.Explain(entry);
        Assert.Equal(Path.Combine(entry.Path, expected), review.RecommendedTarget);
        Assert.Equal(utilities.Length + 1, review.Alternatives.Length);
        Assert.Null(LaunchRanking.Explain(Observe(product, utilities)).RecommendedTarget);
    }

    [Fact]
    public void CompetingShellsCannotBeResolvedByTheNestedCommandLineTool()
    {
        var review = LaunchRanking.Explain(Observe("Shell", "Shell-cmd.exe", "Shell-bash.exe", @"bin\Shell.exe"));
        Assert.True(review.Tied);
        Assert.Null(review.RecommendedTarget);
        Assert.Equal(2, review.Alternatives.Count(a => a.Context == "Shell"));
        Assert.Null(LaunchRanking.Explain(Observe("Shell", "Shell-cmd.exe", @"Tools\Shell-bash.exe")).RecommendedTarget);
    }

    [Fact]
    public void ShortenedNameWithArchitectureVariantIsPreferredToTheVariant()
    {
        var entry = Observe("Acme Task Manager", "Acme.exe", "Acme64.exe", "AcmeService.exe");
        Assert.Equal(Path.Combine(entry.Path, "Acme.exe"), LaunchRanking.Explain(entry).RecommendedTarget);
        Assert.Null(LaunchRanking.Explain(Observe("Acme Task Manager", "Acme.exe")).RecommendedTarget);
    }

    [Fact]
    public void ServiceExtensionDoesNotBecomeAUserTarget()
    {
        var entry = Observe("OrbitService", "OrbitService.exe", "OrbitServiceExt.exe", "OrbitServiceTool.exe");
        var review = LaunchRanking.Explain(entry);
        Assert.Null(review.RecommendedTarget);
        Assert.Equal(Path.Combine(entry.Path, "OrbitService.exe"), review.PrincipalProcess);
    }

    [Fact]
    public void PrincipalServiceIsNotAUserTargetEvenWithManagedHelpers()
    {
        var entry = Observe("ServiceProduct", "ServiceProduct.exe", "ServiceProductHelper.exe",
            "ServiceProductHelper.dll", "ServiceProductHelper.runtimeconfig.json", @"diagnostics\Tool.exe");
        var result = LaunchRanking.Explain(entry);
        Assert.Null(result.RecommendedTarget);
        Assert.Equal(Path.Combine(entry.Path, "ServiceProduct.exe"), result.PrincipalProcess);
        Assert.False(result.Tied);
    }

    [Theory]
    [InlineData("steam_api64.dll")]
    [InlineData("EOSSDK-Win32-Shipping.dll")]
    public void PlatformApiAloneIsNotAGameMarker(string api)
    {
        var entry = Observe("Orbit", "Orbit.exe", api);
        Assert.Equal(TypeEntity.Application, entry.Type);
        Assert.Contains(entry.Evidence, reason => reason.Contains(api));
        Assert.Equal(TypeEntity.Game, Observe("Orbit", "Orbit.exe", api, "UnityPlayer.dll").Type);
        Assert.Null(LaunchRanking.Explain(Observe("Orbit", "bootstrap.exe", api)).RecommendedTarget);
    }
}

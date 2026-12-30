using System.Text;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ContextualMaintenanceTests
{
    [Theory]
    [InlineData("uninstall.exe")]
    [InlineData("uninst.exe")]
    [InlineData("unins000.exe")]
    [InlineData("Uninstall InkPad.exe")]
    public void MaintenanceBesidePeerDoesNotBecomeMain(string utility)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        var folder = fixture.PathFor("apps/InkPad");
        foreach (var name in new[] { "InkPad.exe", utility, "InkPadHelper.exe" })
            fixture.Write("apps/InkPad/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        var discovery = Assert.Single(ApplicationDiscovery.Browse([fixture.PathFor("apps")]).Entries, e => e.Path == folder);
        Assert.Equal(Path.Combine(folder, "InkPad.exe"), discovery.MainExecutable);
        Assert.Contains(discovery.ExecutableHypotheses, e => Path.GetFileName(e.Path) == utility && e.Role == ExecutableRole.Maintenance);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [fixture.PathFor("apps")]);
        var indexed = Assert.Single(IndexedRecognition.Build(index), e => e.Path == folder);
        Assert.Equal(discovery.MainExecutable, indexed.MainExecutable);
        Assert.Contains(indexed.Executables, e => Path.GetFileName(e.Path) == utility && e.Role == ExecutableRole.Maintenance);
        using var output = new StringWriter();
        Assert.True(BrowseCommands.Run(["browse", "--root", fixture.PathFor("apps")], output));
        Assert.Contains("Entry point hypothesis: Maintenance | " + Path.Combine(folder, utility), output.ToString());
    }

    [Fact]
    public void PortableNameContainingUninstallerSurvivesAndArchitectureIsSeparate()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/ToolUninstaller");
        fixture.DirectoryAt("apps/ToolUninstaller/win-x64");
        foreach (var name in new[] { "ToolUninstaller.exe", "uninst.exe", "helper.exe" })
            fixture.Write("apps/ToolUninstaller/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        fixture.Write("apps/ToolUninstaller/win-x64/ToolUninstaller.exe", [1, 2, 3]);
        var folder = fixture.PathFor("apps/ToolUninstaller");
        var result = Assert.Single(ApplicationDiscovery.Browse([fixture.PathFor("apps")]).Entries, e => e.Path == folder);
        Assert.Equal(Path.Combine(folder, "ToolUninstaller.exe"), result.MainExecutable);
        Assert.Contains(result.ExecutableHypotheses, e => Path.GetFileName(e.Path) == "uninst.exe" && e.Role == ExecutableRole.Maintenance);
        Assert.Contains(result.ExecutableHypotheses, e => e.Path.Contains("win-x64") && e.Role == ExecutableRole.PossibleComponent);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [fixture.PathFor("apps")]);
        var indexed = Assert.Single(IndexedRecognition.Build(index), e => e.Path == folder);
        Assert.Equal(result.MainExecutable, indexed.MainExecutable);
    }

    [Fact]
    public void MaintenanceOnlyAndUnmatchedNamesRemainUnresolved()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Maintenance");
        fixture.DirectoryAt("apps/Mystery");
        fixture.Write("apps/Maintenance/uninst.exe", [1]);
        fixture.Write("apps/Maintenance/Uninstall Unknown.exe", [2]);
        fixture.Write("apps/Mystery/strange.exe", [3]);
        var entries = ApplicationDiscovery.Browse([fixture.PathFor("apps")]).Entries;
        var maintenance = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Maintenance"));
        Assert.Null(maintenance.MainExecutable);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, maintenance.Status);
        Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Mystery"));
    }

    [Fact]
    public void VersionedPortableUnderAnotherExecutableKeepsItsOwnRootTarget()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Suite");
        fixture.DirectoryAt("apps/Suite/ToolUninstaller_5.9.0_portable");
        fixture.DirectoryAt("apps/Suite/ToolUninstaller_5.9.0_portable/win-x64");
        var folder = fixture.PathFor("apps/Suite/ToolUninstaller_5.9.0_portable");
        fixture.Write("apps/Suite/Suite.exe", [1]);
        fixture.Write("apps/Suite/ToolUninstaller_5.9.0_portable/ToolUninstaller.exe", [2]);
        fixture.Write("apps/Suite/ToolUninstaller_5.9.0_portable/win-x64/ToolUninstaller.exe", [3]);
        fixture.Write("apps/Suite/ToolUninstaller_5.9.0_portable/win-x64/Helper.exe", [4]);
        fixture.Write("apps/Suite/ToolUninstaller_5.9.0_portable/win-x64/ToolUninstaller.dll", [5]);
        fixture.Write("apps/Suite/ToolUninstaller_5.9.0_portable/win-x64/ToolUninstaller.runtimeconfig.json", [6]);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [fixture.PathFor("apps")]);
        var indexed = Assert.Single(IndexedRecognition.Build(index), e => e.Path == folder);
        Assert.Equal(Path.Combine(folder, "ToolUninstaller.exe"), indexed.MainExecutable);
        Assert.Contains(indexed.Executables, e => e.Path == indexed.MainExecutable && e.Role == ExecutableRole.MainCandidate);
    }

    [Fact]
    public void NamedMaintenanceRequiresContextAndDoesNotHideTheProduct()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        foreach (var name in new[] { "Z", "Uninstall Tool", "Unpaired", "Other" })
            fixture.DirectoryAt("apps/" + name);
        foreach (var path in new[] { "Z/Z.exe", "Z/ZSetup.exe", "Z/ZUninstall.exe",
                     "Uninstall Tool/Uninstall Tool.exe", "Unpaired/Uninstall Unknown.exe",
                     "Other/Other.exe", "Other/ZSetup.exe", "Other/ZUninstall.exe" })
            fixture.Write("apps/" + path, [1]);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [fixture.PathFor("apps")]);
        var results = IndexedRecognition.Build(index).ToDictionary(e => e.Path);
        var z = results[fixture.PathFor("apps/Z")];
        Assert.Equal("Z.exe", Path.GetFileName(z.MainExecutable));
        Assert.Contains(z.Executables, e => Path.GetFileName(e.Path) == "ZSetup.exe" && e.Role == ExecutableRole.Maintenance);
        Assert.Contains(z.Executables, e => Path.GetFileName(e.Path) == "ZUninstall.exe" && e.Role == ExecutableRole.Maintenance);
        var tool = results[fixture.PathFor("apps/Uninstall Tool")];
        Assert.Contains(tool.Executables, e => Path.GetFileName(e.Path) == "Uninstall Tool.exe" &&
            e.Role == ExecutableRole.MainCandidate);
        Assert.Null(tool.MainExecutable);
        Assert.Null(results[fixture.PathFor("apps/Unpaired")].MainExecutable);
        Assert.Null(results[fixture.PathFor("apps/Other")].MainExecutable);
    }
}

using System.Text;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Configuration;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MaintenancePairTests
{
    private const string Folder = @"Q:\Fiction\Editor";
    private const string Additions = """{"version":1,"maintenancePairs":[{"uninstall":"Remove","setup":"Deploy"}]}""";

    private static byte[] Defaults() => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));

    private static PluginSettings Extended() =>
        PluginSettings.ParseWithAdditions(Defaults(), Encoding.UTF8.GetBytes(Additions));

    // Paths are values only. Recognition receives observations without opening files.
    private static DiscoveryEntry Recognize(PluginSettings settings, params string[] files) =>
        ApplicationDiscovery.Recognize(new CandidateFolder(Folder,
            files.Select(file => new CandidateFile(Path.Combine(Folder, file), true)).ToArray()), settings);

    [Fact]
    public void ConfiguredPairRecognizesInstalledProductAndBothMaintenanceExecutables()
    {
        var entry = Recognize(Extended(), "Editor.exe", "EditorRemove.exe", "EditorDeploy.exe");
        Assert.Equal(DiscoveryStatus.Installed, entry.Status);
        Assert.Equal(Path.Combine(Folder, "Editor.exe"), entry.MainExecutable);
        foreach (var file in new[] { "EditorRemove.exe", "EditorDeploy.exe" })
            Assert.Contains(entry.ExecutableHypotheses, h => h.Path == Path.Combine(Folder, file) &&
                h.Role == ExecutableRole.Maintenance);
    }

    [Fact]
    public void OverlappingSuffixesDoNotHideTheSetupMemberOnAnIndexedCard()
    {
        var settings = PluginSettings.ParseWithAdditions(Defaults(),
            Encoding.UTF8.GetBytes(Additions.Replace("Deploy", "ReRemove")));
        var epoch = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [@"Q:\Fiction"],
        [
            new(@"Q:\Fiction", true, null, epoch, false),
            new(Folder, true, null, epoch, false),
            new(Folder + @"\Editor.exe", false, epoch, epoch, false),
            new(Folder + @"\EditorRemove.exe", false, epoch, epoch, false),
            new(Folder + @"\EditorReRemove.exe", false, epoch, epoch, false)
        ], [], epoch);
        var instance = Assert.Single(IndexedCards.Build(index, settings: settings).Cards
            .SelectMany(c => c.Instances), i => i.Path == Folder);
        Assert.Equal(Folder + @"\Editor.exe", instance.MainExecutable);
        Assert.Equal(2, instance.Executables.Count(e => e.Role == ExecutableRole.Maintenance));
        Assert.Null(instance.CatalogId);
    }

    [Fact]
    public void PairForAnotherProductCannotConfirmTheOnlyApplication()
    {
        var entry = Recognize(Extended(), "Editor.exe", "OtherRemove.exe", "OtherDeploy.exe");
        Assert.NotEqual(DiscoveryStatus.Installed, entry.Status);
    }

    [Fact]
    public void PrefixUninstallMatchesProductInSameFolder()
    {
        var entry = Recognize(Extended(), "Editor.exe", "Remove Editor.exe");
        Assert.Equal(DiscoveryStatus.Installed, entry.Status);
        Assert.Equal(Path.Combine(Folder, "Editor.exe"), entry.MainExecutable);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Path == Path.Combine(Folder, "Remove Editor.exe") &&
            h.Role == ExecutableRole.Maintenance);
    }

    [Fact]
    public void MissingOrUnrelatedPartnerDoesNotEstablishInstallation()
    {
        var settings = Extended();
        var missing = Recognize(settings, "Editor.exe", "EditorRemove.exe");
        Assert.NotEqual(DiscoveryStatus.Installed, missing.Status);
        var unrelated = Recognize(settings, "Editor.exe", "EditorRemove.exe", @"Other\EditorDeploy.exe");
        Assert.NotEqual(DiscoveryStatus.Installed, unrelated.Status);
    }

    [Fact]
    public void AdditionsDoNotChangeDefaultRecognition()
    {
        var defaults = PluginSettings.Parse(Defaults());
        var entry = Recognize(defaults, "Editor.exe", "EditorRemove.exe", "EditorDeploy.exe");
        Assert.NotEqual(DiscoveryStatus.Installed, entry.Status);
        Assert.DoesNotContain(entry.ExecutableHypotheses, h =>
            h.Path == Path.Combine(Folder, "EditorRemove.exe") && h.Role == ExecutableRole.Maintenance);
    }

    [Theory]
    [InlineData("""{"version":1,"maintenancePairs":[{"uninstall":"../Remove","setup":"Deploy"}]}""")]
    [InlineData("""{"version":1,"maintenancePairs":[{"uninstall":"Remove","setup":"REMOVE"}]}""")]
    [InlineData("""{"version":1,"maintenancePairs":[{"uninstall":"Remove","setup":"Deploy"},{"uninstall":"REMOVE","setup":"DEPLOY"}]}""")]
    public void InvalidOrDuplicateTokensAreRejected(string json)
    {
        Assert.Throws<InvalidDataException>(() =>
            PluginSettings.ParseWithAdditions(Defaults(), Encoding.UTF8.GetBytes(json)));
    }
}

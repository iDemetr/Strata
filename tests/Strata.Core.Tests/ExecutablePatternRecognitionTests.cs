using System.Text;
using System.Text.Json.Nodes;
using CORE.Library;
using CORE.Indexing;
using CORE.Plugins.Library;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ExecutablePatternRecognitionTests
{
    private static PluginSettings Settings(bool custom, string? sourceMaintenance = null)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var doc = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        var patterns = doc["executablePatterns"]!;
        if (custom)
        {
            patterns["utility"] = @"^tool\.exe$";
            patterns["uninstaller"] = @"^remove\.exe$";
            patterns["bareUninstall"] = "^erase$";
            patterns["version"] = "^release$";
            patterns["shipping"] = @"^game\.exe$";
            patterns["updater"] = @"^refresh\.exe$";
            patterns["auxiliary"] = @"^assist\.exe$";
        }
        if (sourceMaintenance != null) patterns["sourceMaintenance"] = sourceMaintenance;
        return PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));
    }

    [Theory]
    [InlineData(false, "setup.exe", "Editor.exe")]
    [InlineData(true, "tool.exe", "Editor.exe")]
    public void DiscoveryUsesInjectedPatterns(bool custom, string maintenance, string product)
    {
        const string folder = @"Q:\Fiction\Editor";
        var files = new[] { product, maintenance, "setupNotes.exe" }
            .Select(name => new CandidateFile(Path.Combine(folder, name), true)).ToArray();
        var entry = ApplicationDiscovery.Recognize(new CandidateFolder(folder, files, 1), Settings(custom));
        Assert.Equal(ExecutableRole.Maintenance,
            Assert.Single(entry.ExecutableHypotheses, h => Path.GetFileName(h.Path) == maintenance).Role);
        Assert.NotEqual(ExecutableRole.Maintenance,
            Assert.Single(entry.ExecutableHypotheses, h => Path.GetFileName(h.Path) == "setupNotes.exe").Role);
        Assert.Equal(ExecutableRole.MainCandidate,
            Assert.Single(entry.ExecutableHypotheses, h => Path.GetFileName(h.Path) == product).Role);
    }

    [Fact]
    public void InjectedPatternsControlExecutableRolesAndMarkers()
    {
        var settings = Settings(true);
        Assert.True(DiscoverySignals.IsUpdater("refresh.exe", settings));
        Assert.False(DiscoverySignals.IsUpdater("refreshing.exe", settings));
        Assert.True(DiscoverySignals.IsAuxiliary("assist.exe", settings));
        Assert.False(DiscoverySignals.IsAuxiliary("assistant.exe", settings));
        Assert.True(DiscoverySignals.IsUninstaller("remove.exe", settings));
        Assert.False(DiscoverySignals.IsApplicationExecutable("erase.exe", settings));
        Assert.True(DiscoverySignals.IsVersion("release", settings));
        Assert.True(DiscoverySignals.IsGameMarker("game.exe", settings));
    }

    [Fact]
    public void CardsUseInjectedSourceMaintenancePattern()
    {
        const string root = @"Q:\Fiction";
        const string folder = root + @"\Editor";
        const string executable = folder + @"\Blocked.exe";
        const string key = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Fiction";
        var epoch = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [root],
            [new(folder, true, epoch, epoch, false), new(executable, false, epoch, epoch, false)], [], epoch);
        UnconventionalSource[] sources = [new(UnconventionalSourceKind.Registry, key,
            """{"DisplayName":"Example","InstallLocation":"Q:\\Fiction\\Editor"}""", epoch, null)];
        var defaults = IndexedCards.Build(index, sources: sources, includeRegistry: true, settings: Settings(false));
        var custom = IndexedCards.Build(index, sources: sources, includeRegistry: true,
            settings: Settings(false, "^Blocked$"));
        Assert.Contains(defaults.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
        Assert.DoesNotContain(custom.Cards, c => c.Key.StartsWith("claim:", StringComparison.Ordinal));
    }

    [Fact]
    public void NamedUninstallerWithMatchingPeerStillSuggestsInstallation()
    {
        const string folder = @"Q:\Fiction\Editor";
        CandidateFile[] files = [
            new(Path.Combine(folder, "Editor.exe"), true),
            new(Path.Combine(folder, "Uninstall Editor.exe"), true)
        ];
        var entry = ApplicationDiscovery.Recognize(new CandidateFolder(folder, files, 1), Settings(false));
        Assert.Equal(DiscoveryStatus.Installed, entry.Status);
        Assert.Equal(Path.Combine(folder, "Editor.exe"), entry.MainExecutable);
        Assert.Equal(ExecutableRole.Maintenance,
            Assert.Single(entry.ExecutableHypotheses, h => Path.GetFileName(h.Path) == "Uninstall Editor.exe").Role);
    }
}

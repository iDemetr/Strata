using System.Text;
using CORE.History;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class HistorySettingsTests
{
    private static ModuleRegistry WithGameMarker()
    {
        var defaults = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));
        var additions = Encoding.UTF8.GetBytes("""{"version":1,"recognition":{"gameMarkers":["FictionRuntime.dll"]}}""");
        return ModuleRegistry.CreateBundledFromSettings(defaults, additions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HistoryUsesOnlyTheSuppliedRegistry(bool multiRoot)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("Apps");
        fixture.DirectoryAt(Path.Combine("Apps", "Orbit"));
        fixture.Write(Path.Combine("Apps", "Orbit", "Orbit.exe"), []);
        fixture.Write(Path.Combine("Apps", "Orbit", "FictionRuntime.dll"), []);
        var history = fixture.FileAt("custom.json");
        fixture.FileAt("custom.json.lock");
        var plainHistory = fixture.FileAt("plain.json");
        fixture.FileAt("plain.json.lock");
        var custom = WithGameMarker();

        var changed = multiRoot ? CollectionHistory.UpdateRoots([root], history, modules: custom)
            : CollectionHistory.Update(root, history, modules: custom);
        var plain = CollectionHistory.Update(root, plainHistory);

        Assert.Equal("Game", Assert.Single(changed.Installations).ProductType);
        Assert.Equal("Application", Assert.Single(plain.Installations).ProductType);
    }

    [Theory]
    [InlineData(ModuleRegistry.HistoryModule, false)]
    [InlineData(ModuleRegistry.HistoryModule, true)]
    [InlineData(ModuleRegistry.CandidateSourceModule, false)]
    [InlineData(ModuleRegistry.CandidateSourceModule, true)]
    public void DisabledRequiredModuleLeavesHistoryUnchanged(string module, bool multiRoot)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("Apps");
        var history = fixture.FileAt("history.json");
        fixture.FileAt("history.json.lock");
        CollectionHistory.Update(root, history);
        var original = File.ReadAllBytes(history);
        var modules = ModuleRegistry.CreateBundled();
        Assert.True(modules.SetEnabled(module, false));

        Assert.Throws<InvalidOperationException>(() =>
        {
            if (multiRoot) CollectionHistory.UpdateRoots([root], history, modules: modules);
            else CollectionHistory.Update(root, history, modules: modules);
        });
        Assert.Equal(original, File.ReadAllBytes(history));
    }
}

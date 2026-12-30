using System;
using System.IO;
using System.Linq;
using CORE.Logic.Detectors;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PluginModulesTests : IDisposable
{
    private readonly ConfinedFixture fixture = new();

    [Fact]
    public void BundledModulesRecognizeAndSuggestWithoutChangingFiles()
    {
        var cache = fixture.DirectoryAt("Cache");
        fixture.Write(@"Cache\data.cache", System.Text.Encoding.UTF8.GetBytes("keep this"));
        var file = fixture.PathFor(@"Cache\data.cache");
        var modules = ModuleRegistry.CreateBundled();
        Assert.Contains(modules.List(), module => module.Id == ModuleRegistry.FolderModule);
        Assert.Equal("Matched", FolderInspector.Inspect(cache, modules: modules).Outcome);
        Assert.Equal(ModuleRegistry.CacheModule, Assert.Single(modules.Suggest(cache)).ModuleId);

        Assert.True(modules.SetEnabled(ModuleRegistry.CacheModule, false));
        Assert.False(modules.Inspect(ModuleRegistry.CacheModule)!.Enabled);
        Assert.Empty(modules.Suggest(cache));
        var report = FolderInspector.Inspect(cache, modules: modules);
        Assert.Equal("Cache", Assert.Single(report.Candidates).Detector);
        Assert.Equal("keep this", File.ReadAllText(file));
        Assert.Equal(new[] { file }, Directory.GetFiles(cache));
        Assert.True(modules.SetEnabled(ModuleRegistry.CacheModule, true));
        Assert.Single(modules.Suggest(cache));
    }

    [Fact]
    public void MonitoringSourceIsRegisteredAndCanBeDisabled()
    {
        var modules = ModuleRegistry.CreateBundled();
        var source = Assert.Single(modules.MonitorSources(), source => source.ModuleId == ModuleRegistry.HistoryModule);
        Assert.Equal(ModuleRegistry.HistoryModule, source.ModuleId);
        Assert.Equal("snapshot", source.Kind);
        Assert.True(modules.SetEnabled(source.ModuleId, false));
        Assert.DoesNotContain(modules.MonitorSources(), source => source.ModuleId == ModuleRegistry.HistoryModule);
        Assert.False(modules.SetEnabled("missing", false));
    }

    [Fact]
    public void DisablingRecognitionDoesNotDisableMaintenance()
    {
        var cache = fixture.DirectoryAt("Cache");
        var modules = ModuleRegistry.CreateBundled();
        modules.SetEnabled(ModuleRegistry.FolderModule, false);
        Assert.Equal("NoMatch", FolderInspector.Inspect(cache, modules: modules).Outcome);
        Assert.Single(modules.Suggest(cache));
    }

    [Fact]
    public void DisabledCapabilitiesFailBeforeOpeningOrReadingAnything()
    {
        var modules = ModuleRegistry.CreateBundled();
        Assert.True(modules.SetEnabled(ModuleRegistry.IndexMonitorModuleId, false));
        Assert.True(modules.SetEnabled(ModuleRegistry.InventoryModuleId, false));
        Assert.True(modules.SetEnabled(ModuleRegistry.IndexedCardsModuleId, false));

        Assert.Throws<InvalidOperationException>(() => modules.OpenIndexMonitor(null!));
        Assert.Throws<InvalidOperationException>(() => modules.RefreshInventory(null!, null));
        Assert.Throws<InvalidOperationException>(() => modules.BuildIndexedCards(null!));

        Assert.True(modules.SetEnabled(ModuleRegistry.IndexMonitorModuleId, true));
        Assert.Contains(modules.MonitorSources(), source => source.ModuleId == ModuleRegistry.IndexMonitorModuleId);
        Assert.Throws<InvalidOperationException>(() => modules.RefreshInventory(null!, null));
    }
    public void Dispose() => fixture.Dispose();
}

using System;
using System.IO;
using System.Linq;
using CORE.Logic.Detectors;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PluginModulesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataModules-");

    [Fact]
    public void BundledModulesRecognizeAndSuggestWithoutChangingFiles()
    {
        var cache = root.CreateSubdirectory("Cache").FullName;
        var file = Path.Combine(cache, "data.cache");
        File.WriteAllText(file, "keep this");
        var modules = ModuleRegistry.CreateBundled();
        Assert.Equal(6, modules.List().Length);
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
        var source = Assert.Single(modules.MonitorSources());
        Assert.Equal(ModuleRegistry.HistoryModule, source.ModuleId);
        Assert.Equal("snapshot", source.Kind);
        Assert.True(modules.SetEnabled(source.ModuleId, false));
        Assert.Empty(modules.MonitorSources());
        Assert.False(modules.SetEnabled("missing", false));
    }

    [Fact]
    public void DisablingRecognitionDoesNotDisableMaintenance()
    {
        var cache = root.CreateSubdirectory("Cache").FullName;
        var modules = ModuleRegistry.CreateBundled();
        modules.SetEnabled(ModuleRegistry.FolderModule, false);
        Assert.Equal("NoMatch", FolderInspector.Inspect(cache, modules: modules).Outcome);
        Assert.Single(modules.Suggest(cache));
    }

    public void Dispose() => root.Delete(recursive: true);
}
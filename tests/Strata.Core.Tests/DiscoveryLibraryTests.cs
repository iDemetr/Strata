using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.Library;
using CORE.History;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DiscoveryLibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataLibrary-");

    private string Folder(string relative, params string[] files)
    {
        var folder = root.CreateSubdirectory(relative).FullName;
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), "");
        return folder;
    }

    [Fact]
    public void MultipleRootsKeepProductPathsAndAssociateUpdater()
    {
        var collection = Folder("Collection");
        var game = Folder(@"Collection\Games\Publisher\Star Voyage", "StarVoyage.exe", "UnityPlayer.dll", "unins000.exe");
        var updater = Folder(@"Collection\Games\Publisher\Star Voyage\Updater", "Updater.exe");
        var portable = Folder("PortableRoot");
        var editor = Folder(@"PortableRoot\InkPad");
        var bin = Folder(@"PortableRoot\InkPad\bin\x64", "InkPad.exe");
        var result = ApplicationDiscovery.Discover(new[] { collection, portable });
        Assert.True(result.IsComplete);
        var star = Assert.Single(result.Search("Star Voyage"), e => e.Status != DiscoveryStatus.InsufficientEvidence);
        Assert.Equal(game, star.Path);
        Assert.Equal(TypeEntity.Game, star.Type);
        Assert.Equal(DiscoveryStatus.Installed, star.Status);
        Assert.Equal(Path.Combine(game, "StarVoyage.exe"), star.MainExecutable);
        Assert.Equal(Path.Combine(updater, "Updater.exe"), Assert.Single(star.Components).Path);
        Assert.Equal(TypeEntity.Updater, star.Components[0].Kind);
        Assert.Equal(TypeEntity.Updater, Assert.Single(result.Library.Products[game].Components).Type);
        var ink = Assert.Single(result.Search("InkPad"), e => e.Status != DiscoveryStatus.InsufficientEvidence);
        Assert.Equal(editor, ink.Path);
        Assert.Equal(DiscoveryStatus.FolderRunnable, ink.Status);
        Assert.Equal(Path.Combine(bin, "InkPad.exe"), ink.MainExecutable);
        Assert.Equal(2, result.Library.Products.Count);
    }

    [Theory]
    [InlineData("FooUpdater.exe")]
    [InlineData("FooSetup.exe")]
    [InlineData("FooUninstaller.exe")]
    public void MaintenanceExecutablesNeverBecomeMain(string file)
    {
        var collection = Folder("Collection");
        var only = Folder(@"Collection\Only", file);
        var paired = Folder(@"Collection\Paired", file, "RealTool.exe");
        var result = ApplicationDiscovery.Discover(new[] { collection });
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, result.Entries.Single(e => e.Path == only).Status);
        Assert.Equal(Path.Combine(paired, "RealTool.exe"), result.Entries.Single(e => e.Path == paired).MainExecutable);
        Assert.Single(result.Library.Products);
    }

    [Fact]
    public void UnknownAndAmbiguousFilesDoNotBecomeCertainProducts()
    {
        var collection = Folder("Collection");
        var ambiguous = Folder(@"Collection\Mystery", "Alpha.exe", "Beta.exe");
        Folder(@"Collection\Archive\OldTool", "OldTool.exe");
        Folder(@"Collection\Extensions\Plugin", "Plugin.exe");
        Folder(@"Collection\Notes", "package.json", "library.dll");
        var result = ApplicationDiscovery.Discover(new[] { collection });
        var item = result.Entries.Single(e => e.Path == ambiguous);
        Assert.True(item.Ambiguous);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, item.Status);
        Assert.Empty(result.Library.Products);
    }

    [Fact]
    public void NestedHistoryRetainsExecutableEvidenceAndAmbiguity()
    {
        var collection = Folder("Collection");
        var game = Folder(@"Collection\Games\Publisher\Orbit");
        Folder(@"Collection\Games\Publisher\Orbit\bin\x64", "Orbit.exe", "UnityPlayer.dll");
        var ambiguous = Folder(@"Collection\Games\Publisher\Mystery", "Alpha.exe", "Beta.exe", "GameAssembly.dll");
        var history = Path.Combine(root.FullName, "history.json");
        var first = CollectionHistory.Update(collection, history);
        var candidate = first.Installations.Single(i => i.Paths.Contains(ambiguous));
        Assert.Empty(candidate.Executables);
        Assert.Contains(first.Installations, i => i.Paths.Contains(game) && i.Executables.Any(e => e.Name == "Orbit.exe"));
        var result = ApplicationDiscovery.Discover(new[] { collection });
        var entry = result.Entries.Single(e => e.Path == ambiguous);
        Assert.Equal(TypeEntity.Game, entry.Type);
        Assert.True(entry.Ambiguous);
        Assert.Null(entry.MainExecutable);
        var second = CollectionHistory.Update(collection, history);
        Assert.Contains(second.IdentityChanges, c => c.Kind == "AmbiguousIdentity" && c.CurrentPaths.Contains(ambiguous));
        Assert.DoesNotContain(second.IdentityChanges, c => c.Kind == "PossibleReplacement" && c.CurrentPaths.Contains(ambiguous));
        Assert.Equal(first.Installations.Single(i => i.Paths.Contains(game)).Id,
            second.Installations.Single(i => i.Paths.Contains(game)).Id);
    }

    [Fact]
    public void BrowseReportsMissingRootWhileStrictDiscoveryFails()
    {
        var collection = Folder("Collection");
        Folder(@"Collection\Editor", "Editor.exe");
        var missing = Path.Combine(root.FullName, "Missing");
        Assert.ThrowsAny<IOException>(() => ApplicationDiscovery.Discover(new[] { collection, missing }));
        var result = ApplicationDiscovery.Browse(new[] { collection, missing });
        Assert.False(result.IsComplete);
        Assert.Equal(missing, Assert.Single(result.Issues).Path);
        Assert.Single(result.Library.Products);
    }

    [Fact]
    public void SourceAndSearchCanBeReplacedThroughRegisteredModules()
    {
        var collection = Folder("Collection");
        var modules = ModuleRegistry.CreateBundled();
        modules.SetEnabled(ModuleRegistry.CandidateSourceModule, false);
        modules.SetEnabled(ModuleRegistry.SearchModule, false);
        modules.Register(new TestSource(collection));
        modules.Register(new TestSearch());
        var result = ApplicationDiscovery.Discover(new[] { collection }, modules);
        Assert.Equal("Synthetic", Assert.Single(result.Library.Products).Value.Name);
        Assert.Equal("Synthetic", Assert.Single(result.Search("ignored")).Name);
        modules.SetEnabled("test-search", false);
        Assert.Throws<InvalidOperationException>(() => result.Search("ignored"));
        modules.SetEnabled("test-source", false);
        Assert.Throws<InvalidOperationException>(() => ApplicationDiscovery.Discover(new[] { collection }, modules));
    }

    private sealed class TestSource(string path) : StrataModule("test-source", "Test source", ModuleKind.Source, "Test"), ICandidateSource
    {
        public IEnumerable<CandidateFolder> Enumerate(IReadOnlyList<string> roots, List<DiscoveryIssue>? issues) =>
            [new(Path.Combine(path, "Synthetic"), [new(Path.Combine(path, "Synthetic", "Synthetic.exe"), true)])];
    }

    private sealed class TestSearch() : StrataModule("test-search", "Test search", ModuleKind.Search, "Test"), ISearchModule
    {
        public DiscoveryEntry[] Search(IReadOnlyList<DiscoveryEntry> entries, string query) => entries.ToArray();
    }

    public void Dispose() => root.Delete(recursive: true);
}
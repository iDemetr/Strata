using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexMapCliTests
{
    [Fact]
    public void AlternateSelectedExecutableRequiresMatchingIndexedEvidence()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional A"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var index = fixture.FileAt("index.json");
        var apps = fixture.PathFor("apps");
        CatalogStore.Initialize(catalog);
        var copy = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CollectionHistory.Update(apps, history, catalog);
        var old = PathIndex.Refresh(index, [apps]);
        fixture.Write("apps/InkPad/alternate.exe", Encoding.UTF8.GetBytes("alternate"));
        CatalogStore.Edit(catalog, copy.Id, new(Executable: "alternate.exe"));
        CollectionHistory.Update(apps, history, catalog);
        var latest = CollectionHistory.LatestReviewObservations(history);
        var staleBinding = ApplicationStorage.Build(old, latest).Applications.Single(a => a.Id == copy.Id.ToString("N"));
        Assert.True(staleBinding.BindingUncertain);
        Assert.Contains("SelectedExecutableUnverified", staleBinding.BindingReasons);
        Assert.Equal(0, staleBinding.Total.Files);
        var refreshed = PathIndex.Refresh(index, [apps]);
        var bound = ApplicationStorage.Build(refreshed, latest).Applications.Single(a => a.Id == copy.Id.ToString("N"));
        Assert.False(bound.BindingUncertain);
        Assert.Equal(20L, bound.Total.FreshKnownBytes);
        Assert.True(IndexCommands.Run(["index", "applications", index, history]));
    }

    [Fact]
    public void ApplicationMapSeparatesSharedFilesAndDoesNotTransferThemToReplacement()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("apps/InkPadCopy");
        fixture.DirectoryAt("shared");
        fixture.DirectoryAt("InkPadArchive");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional A"));
        fixture.Write("apps/InkPadCopy/InkPadCopy.exe", Encoding.UTF8.GetBytes("fictional BB"));
        fixture.Write("shared/trace.log", Encoding.UTF8.GetBytes("log!"));
        fixture.Write("InkPadArchive/notes.txt", Encoding.UTF8.GetBytes("unrelated"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var index = fixture.FileAt("index.json");
        var apps = fixture.PathFor("apps");
        var shared = fixture.PathFor("shared");
        var archive = fixture.PathFor("InkPadArchive");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        var second = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPadCopy"), "InkPadCopy.exe");
        CatalogStore.LinkFolder(catalog, first.Id, shared, "Logs");
        CatalogStore.LinkFolder(catalog, second.Id, shared, "Logs");
        CollectionHistory.Update(apps, history, catalog);
        var indexed = PathIndex.Refresh(index, [apps, shared, archive]);
        var report = ApplicationStorage.Build(indexed, CollectionHistory.LatestReviewObservations(history));
        var a = report.Applications.Single(r => r.Id == first.Id.ToString("N"));
        var b = report.Applications.Single(r => r.Id == second.Id.ToString("N"));
        Assert.False(a.BindingUncertain);
        Assert.False(b.BindingUncertain);
        Assert.Equal(15L, a.Total.FreshKnownBytes);
        Assert.Equal(16L, b.Total.FreshKnownBytes);
        Assert.Equal(4L, a.Shared.FreshKnownBytes);
        Assert.Equal(4L, b.Shared.FreshKnownBytes);
        Assert.Null(report.SafeRemovalBytes);
        var scoped = StorageMap.Build(indexed, fixture.PathFor("apps/InkPad"));
        Assert.Equal(11L, scoped.TotalKnownBytes);
        Assert.DoesNotContain(scoped.Directories, d => d.Path == archive);
        var originalIndex = File.ReadAllBytes(index);
        var originalHistory = File.ReadAllBytes(history);
        Assert.True(IndexCommands.Run(["index", "map", index, "--installation", fixture.PathFor("apps/InkPad")]));
        Assert.True(IndexCommands.Run(["index", "applications", index, history]));
        Assert.Equal(originalIndex, File.ReadAllBytes(index));
        Assert.Equal(originalHistory, File.ReadAllBytes(history));

        var exe = fixture.PathFor("apps/InkPad/InkPad.exe");
        File.WriteAllBytes(exe, Encoding.UTF8.GetBytes("different A"));
        _ = fixture.PathFor("apps/InkPad/InkPad.exe");
        var replacement = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CollectionHistory.Update(apps, history, catalog);
        indexed = PathIndex.Refresh(index, [apps, shared, archive]);
        report = ApplicationStorage.Build(indexed, CollectionHistory.LatestReviewObservations(history));
        Assert.DoesNotContain(report.Applications, r => r.Id == first.Id.ToString("N"));
        var next = report.Applications.Single(r => r.Id == replacement.Id.ToString("N"));
        Assert.Equal(11L, next.Total.FreshKnownBytes);
        Assert.Equal(0L, next.Shared.FreshKnownBytes);
        Assert.DoesNotContain(shared, next.Scopes);
    }
}

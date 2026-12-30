using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedHistoryTests
{
    [Fact]
    [Trait("Requirement", "COV-6")]
    public void OfflineSecondRootDoesNotReplaceTheSnapshotAndCanReconnect()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("second");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        var second = fixture.PathFor("second");
        var baseline = CollectionHistory.UpdateRoots([apps, second], history);
        Assert.NotEmpty(baseline.Installations);
        var bytes = File.ReadAllBytes(history);
        fixture.MoveDirectory("second", "offline");
        Assert.ThrowsAny<IOException>(() => CollectionHistory.UpdateRoots([apps, second], history));
        Assert.Equal(bytes, File.ReadAllBytes(history));
        fixture.MoveDirectory("offline", "second");
        var restored = CollectionHistory.UpdateRoots([apps, second], history);
        Assert.Equal(2, restored.SnapshotCount);
        Assert.Empty(restored.Missing);
    }

    [Fact]
    public void IdenticalTentativeCopiesDoNotAccumulatePassportsOnRescan()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/first");
        fixture.DirectoryAt("apps/second");
        var first = fixture.PathFor("apps/first");
        var second = fixture.PathFor("apps/second");
        var history = fixture.FileAt("history.json");
        InstallationObservation Observe(string path) => new("", "InkPad", "Application", [path],
            [new("InkPad.exe", 10, 123)]) { PhysicalPath = path };
        (InstallationObservation[], HashSet<string>) Scan(string[] _) => ([Observe(first), Observe(second)], new());
        for (var i = 0; i < 3; i++)
        {
            var delta = CollectionHistory.UpdateRootsForTest([fixture.PathFor("apps")], history, Scan);
            Assert.Equal(2, delta.Installations.Count);
            Assert.All(delta.Installations, item => Assert.True(item.PassportIdentityAmbiguous));
            Assert.Empty(CollectionHistory.ListPassports(history));
        }
    }

    [Fact]
    public void UniqueTentativeObservationKeepsOnePassportWithoutConfirmingIdentity()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        var path = fixture.PathFor("apps/InkPad");
        var history = fixture.FileAt("history.json");
        (InstallationObservation[], HashSet<string>) Scan(string[] _) =>
            ([new("", "InkPad", "Application", [path], [new("InkPad.exe", 10, 123)]) { PhysicalPath = path }], new());
        var baseline = CollectionHistory.UpdateRootsForTest([fixture.PathFor("apps")], history, Scan);
        Assert.False(Assert.Single(baseline.Installations).PassportIdentityAmbiguous);
        var first = Assert.Single(CollectionHistory.ListPassports(history));
        Assert.Null(first.CatalogId);
        CollectionHistory.UpdateRootsForTest([fixture.PathFor("apps")], history, Scan);
        var next = Assert.Single(CollectionHistory.ListPassports(history));
        Assert.Equal(first.Id, next.Id);
        Assert.True(next.InLatestSnapshot);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.AddPassportAssociation(
            history, next.Id, "Shortcut", "fictional reference", "operator", true));
    }

    [Fact]
    [Trait("Requirement", "COV-6")]
    public void FailedAndInterruptedObservationsLeaveTheLastSnapshotIntact()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        var apps = fixture.PathFor("apps");
        var history = fixture.FileAt("history.json");
        CollectionHistory.UpdateRootsForTest([apps], history, _ => ([], new()));
        var original = File.ReadAllBytes(history);
        Assert.Throws<UnauthorizedAccessException>(() =>
            CollectionHistory.UpdateRootsForTest([apps], history, _ => throw new UnauthorizedAccessException()));
        Assert.Equal(original, File.ReadAllBytes(history));
        Assert.Throws<OperationCanceledException>(() =>
            CollectionHistory.UpdateRootsForTest([apps], history, _ => throw new OperationCanceledException()));
        Assert.Equal(original, File.ReadAllBytes(history));
        Assert.False(File.Exists(fixture.PathFor("history.json.lock")));
    }

    [Fact]
    public void CatalogPassportAndFolderHistorySurviveAbsenceWithoutInventingUninstall()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("holding");
        fixture.DirectoryAt("saves");
        fixture.DirectoryAt("cache");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional A"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        var saves = fixture.PathFor("saves");
        var copy = fixture.PathFor("apps/InkPad");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, copy, "InkPad.exe");
        CatalogStore.LinkFolder(catalog, entry.Id, saves, "Saves");
        CatalogStore.LinkFolder(catalog, entry.Id, fixture.PathFor("cache"), "Cache");
        CatalogStore.SetExclusion(catalog, entry.Id, fixture.PathFor("cache"), true);
        var baseline = CollectionHistory.Update(apps, history, catalog);
        var id = entry.Id.ToString("N");
        var observed = baseline.Installations.Single(i => i.CatalogId == id);
        Assert.Contains(observed.Folders, f => f.Path == saves);
        Assert.DoesNotContain(observed.Folders, f => f.Path == fixture.PathFor("cache"));
        Assert.True(CollectionHistory.FolderAssociations(saves, history).Single().InLatestSnapshot);
        Assert.True(HistoryCommands.Run(["history", "owners", saves, history]));
        Assert.Throws<InvalidOperationException>(() =>
            CollectionHistory.RecordConfirmedUninstall(history, id, DateTimeOffset.UtcNow, "operator"));
        var beforeFailure = File.ReadAllBytes(history);
        Assert.ThrowsAny<IOException>(() => CollectionHistory.Update(fixture.PathFor("missing"), history, catalog));
        Assert.Equal(beforeFailure, File.ReadAllBytes(history));

        fixture.MoveDirectory("apps/InkPad", "holding/InkPad");
        var absent = CollectionHistory.Update(apps, history, catalog);
        Assert.DoesNotContain(absent.Installations, i => i.CatalogId == id);
        Assert.Empty(CollectionHistory.UninstallEvidence(history));
        var former = CollectionHistory.FolderAssociations(saves, history).Single();
        Assert.Equal(id, former.InstallationId);
        Assert.False(former.InLatestSnapshot);
        Assert.True(HistoryCommands.Run(["history", "owners", saves, history]));
        CollectionHistory.RecordConfirmedUninstall(history, id, DateTimeOffset.UtcNow, "fictional operator");
        Assert.Equal(id, CollectionHistory.UninstallEvidence(history).Single().InstallationId);

        fixture.DirectoryAt("apps/InkPad");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional B"));
        var replacement = CatalogStore.Add(catalog, copy, "InkPad.exe");
        var next = CollectionHistory.Update(apps, history, catalog);
        Assert.Contains(next.Installations, i => i.CatalogId == replacement.Id.ToString("N"));
        Assert.DoesNotContain(next.Installations, i => i.CatalogId == id);
        Assert.False(CollectionHistory.FolderAssociations(saves, history).Single().InLatestSnapshot);
    }

    [Fact]
    public void ConfirmedRelinkPreservesPassportAndHistoricalFolderAssociation()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("saves");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CatalogStore.LinkFolder(catalog, entry.Id, fixture.PathFor("saves"), "Saves");
        CollectionHistory.Update(apps, history, catalog);
        var moved = fixture.MoveDirectory("apps/InkPad", "apps/InkPadMoved");
        CatalogStore.Relink(catalog, entry.Id, moved, true);
        var delta = CollectionHistory.Update(apps, history, catalog);
        Assert.Contains(delta.Installations, i => i.CatalogId == entry.Id.ToString("N") && i.PhysicalPath == moved);
        Assert.Contains(delta.IdentityChanges, c => c.Kind == "CatalogPathChanged");
        var association = CollectionHistory.FolderAssociations(fixture.PathFor("saves"), history).Single();
        Assert.True(association.InLatestSnapshot);
        Assert.Equal(moved, association.InstallationPath);
    }
}

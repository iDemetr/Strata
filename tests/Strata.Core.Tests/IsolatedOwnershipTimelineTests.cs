using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedOwnershipTimelineTests
{
    [Fact]
    public void ReassignmentProducesSeparateIntervalsWithoutInterruptingSharedOwner()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/A");
        fixture.DirectoryAt("apps/B");
        fixture.DirectoryAt("apps/Shared");
        fixture.DirectoryAt("saves");
        fixture.DirectoryAt("second");
        fixture.DirectoryAt("holding");
        fixture.Write("apps/A/A.exe", Encoding.UTF8.GetBytes("fictional A"));
        fixture.Write("apps/B/B.exe", Encoding.UTF8.GetBytes("fictional B"));
        fixture.Write("apps/Shared/Shared.exe", Encoding.UTF8.GetBytes("fictional shared"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        var second = fixture.PathFor("second");
        var saves = fixture.PathFor("saves");
        CatalogStore.Initialize(catalog);
        var a = CatalogStore.Add(catalog, fixture.PathFor("apps/A"), "A.exe");
        var b = CatalogStore.Add(catalog, fixture.PathFor("apps/B"), "B.exe");
        var shared = CatalogStore.Add(catalog, fixture.PathFor("apps/Shared"), "Shared.exe");
        CatalogStore.LinkFolder(catalog, a.Id, saves, "Saves");
        CatalogStore.LinkFolder(catalog, shared.Id, saves, "Saves");
        CollectionHistory.UpdateRoots([apps, second], history, catalog);

        CatalogStore.UnlinkFolder(catalog, a.Id, saves);
        CatalogStore.LinkFolder(catalog, b.Id, saves, "Saves");
        CollectionHistory.UpdateRoots([apps, second], history, catalog);
        var original = File.ReadAllBytes(history);
        fixture.MoveDirectory("second", "holding/offline");
        Assert.ThrowsAny<IOException>(() => CollectionHistory.UpdateRoots([apps, second], history, catalog));
        Assert.Equal(original, File.ReadAllBytes(history));
        fixture.MoveDirectory("holding/offline", "second");

        CatalogStore.UnlinkFolder(catalog, b.Id, saves);
        CatalogStore.LinkFolder(catalog, a.Id, saves, "Saves");
        CollectionHistory.UpdateRoots([apps, second], history, catalog);
        var rows = CollectionHistory.FolderAssociations(saves, history);
        Assert.Equal(4, rows.Length);
        var aRows = rows.Where(r => r.InstallationId == a.Id.ToString("N")).ToArray();
        Assert.Equal(2, aRows.Length);
        Assert.True(aRows[0].InLatestSnapshot);
        Assert.False(aRows[1].InLatestSnapshot);
        Assert.True(aRows[0].FirstSeenUtc >= aRows[1].LastSeenUtc);
        Assert.True(Array.IndexOf(rows, aRows[0]) < Array.IndexOf(rows, aRows[1]));
        var bRow = Assert.Single(rows, r => r.InstallationId == b.Id.ToString("N"));
        Assert.False(bRow.InLatestSnapshot);
        var sharedRow = Assert.Single(rows, r => r.InstallationId == shared.Id.ToString("N"));
        Assert.True(sharedRow.InLatestSnapshot);
        Assert.True(sharedRow.FirstSeenUtc <= aRows[1].FirstSeenUtc);
        Assert.True(sharedRow.LastSeenUtc >= aRows[0].LastSeenUtc);
    }

    [Fact]
    public void ReturnedCatalogCopyDoesNotReuseOldUninstallEvidenceForAnotherAbsence()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("holding");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var apps = fixture.PathFor("apps");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        var id = entry.Id.ToString("N");
        CollectionHistory.Update(apps, history, catalog);
        fixture.MoveDirectory("apps/InkPad", "holding/InkPad");
        CollectionHistory.Update(apps, history, catalog);
        Assert.Equal("NotObserved", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        CollectionHistory.RecordConfirmedUninstall(history, id, DateTimeOffset.UtcNow, "fictional operator");
        Assert.Equal("ConfirmedUninstall", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        fixture.MoveDirectory("holding/InkPad", "apps/InkPad");
        CollectionHistory.Update(apps, history, catalog);
        Assert.Equal("Observed", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        fixture.MoveDirectory("apps/InkPad", "holding/InkPad");
        CollectionHistory.Update(apps, history, catalog);
        Assert.Equal("NotObserved", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        Assert.Equal(id, Assert.Single(CollectionHistory.UninstallEvidence(history)).InstallationId);
        CollectionHistory.RecordConfirmedUninstall(history, id, DateTimeOffset.UtcNow, "second fictional confirmation");
        Assert.Equal("ConfirmedUninstall", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        Assert.Equal(2, CollectionHistory.UninstallEvidence(history).Length);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.RecordConfirmedUninstall(
            history, id, DateTimeOffset.UtcNow, "duplicate confirmation"));
    }
}

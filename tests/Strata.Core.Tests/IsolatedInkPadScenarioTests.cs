using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedInkPadScenarioTests
{
    [Fact]
    public void ChoicesFollowOnlyTheExplicitCopyAcrossRootsAndTemporaryAbsence()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("appsA");
        fixture.DirectoryAt("appsB");
        fixture.DirectoryAt("holding");
        fixture.DirectoryAt("appsA/InkPad");
        fixture.DirectoryAt("appsA/InkPadCopy");
        fixture.DirectoryAt("data");
        fixture.DirectoryAt("data/settings");
        fixture.DirectoryAt("data/cache");
        var image = Encoding.UTF8.GetBytes("fictional InkPad primary");
        var alternate = Encoding.UTF8.GetBytes("fictional InkPad alternate");
        foreach (var folder in new[] { "appsA/InkPad", "appsA/InkPadCopy" })
        {
            fixture.Write(folder + "/InkPad.exe", image);
            fixture.Write(folder + "/InkPadAlt.exe", alternate);
        }

        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var roots = new[] { fixture.PathFor("appsA"), fixture.PathFor("appsB") };
        var settings = fixture.PathFor("data/settings");
        var cache = fixture.PathFor("data/cache");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor("appsA/InkPad"), "InkPad.exe", "InkPad");
        var second = CatalogStore.Add(catalog, fixture.PathFor("appsA/InkPadCopy"), "InkPad.exe", "InkPad");
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(first.Sha256, second.Sha256);
        CatalogStore.Edit(catalog, first.Id, new(DisplayName: "My InkPad", Category: "Editors",
            Tags: ["writing"], Favorite: true, Executable: "InkPadAlt.exe"));
        CatalogStore.LinkFolder(catalog, first.Id, settings, "Settings");
        CatalogStore.LinkFolder(catalog, first.Id, cache, "Cache");
        CatalogStore.SetExclusion(catalog, first.Id, cache, true);
        CatalogStore.Edit(catalog, second.Id, new(Hidden: true));

        // Reopen the catalog and run discovery before recording the first snapshot.
        var reopened = CatalogStore.Read(catalog);
        Assert.Equal("InkPadAlt.exe", reopened.Single(e => e.Id == first.Id).Executable);
        Assert.True(reopened.Single(e => e.Id == second.Id).Hidden);
        _ = ApplicationDiscovery.Browse(roots);
        CollectionHistory.UpdateRoots(roots, history, catalog);
        Assert.True(CollectionHistory.ShowPassport(history, first.Id).InLatestSnapshot);
        Assert.True(CollectionHistory.ShowPassport(history, second.Id).InLatestSnapshot);

        var moved = fixture.MoveDirectory("appsA/InkPad", "appsB/InkPad");
        fixture.DirectoryAt("appsA/InkPad");
        fixture.Write("appsA/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("unrelated replacement"));
        fixture.Write("appsA/InkPad/InkPadAlt.exe", Encoding.UTF8.GetBytes("unrelated alternate"));
        Assert.Equal(CatalogStatus.Changed, CatalogStore.Check(CatalogStore.Read(catalog).Single(e => e.Id == first.Id)));
        Assert.Throws<ArgumentException>(() => CatalogStore.Relink(catalog, first.Id, moved, false));
        CatalogStore.Relink(catalog, first.Id, moved, true);
        var replacement = CatalogStore.Add(catalog, fixture.PathFor("appsA/InkPad"), "InkPad.exe", "InkPad");
        Assert.NotEqual(first.Id, replacement.Id);
        CollectionHistory.UpdateRoots(roots, history, catalog);

        // Empty the second collection root to simulate an unavailable copy without
        // disconnecting a real volume. The original history roots remain unchanged.
        fixture.MoveDirectory("appsB/InkPad", "holding/InkPad");
        CollectionHistory.UpdateRoots(roots, history, catalog);
        Assert.False(CollectionHistory.ShowPassport(history, first.Id).InLatestSnapshot);
        Assert.True(CollectionHistory.ShowPassport(history, second.Id).InLatestSnapshot);
        Assert.Equal(CatalogStatus.Missing, CatalogStore.Check(CatalogStore.Read(catalog).Single(e => e.Id == first.Id)));
        fixture.MoveDirectory("holding/InkPad", "appsB/InkPad");
        CollectionHistory.UpdateRoots(roots, history, catalog);

        reopened = CatalogStore.Read(catalog);
        var restored = reopened.Single(e => e.Id == first.Id);
        var hidden = reopened.Single(e => e.Id == second.Id);
        var unrelated = reopened.Single(e => e.Id == replacement.Id);
        Assert.Equal(moved, restored.Path);
        Assert.Equal("InkPadAlt.exe", restored.Executable);
        Assert.Equal(CatalogStatus.Available, CatalogStore.Check(restored));
        Assert.Equal("My InkPad", restored.DisplayName);
        Assert.Equal("Editors", restored.Category);
        Assert.Equal(["writing"], restored.Tags);
        Assert.True(restored.Favorite);
        Assert.Contains(restored.Folders, f => f.Path == settings && f.Role == "Settings");
        Assert.True(CatalogStore.IsExcluded(restored, cache));
        Assert.True(hidden.Hidden);
        Assert.False(hidden.Favorite);
        Assert.Empty(hidden.Folders);
        Assert.Null(unrelated.DisplayName);
        Assert.False(unrelated.Favorite);
        Assert.Empty(unrelated.Tags);
        Assert.Empty(unrelated.Folders);
        Assert.Empty(unrelated.Exclusions);

        var passport = CollectionHistory.ShowPassport(history, first.Id);
        Assert.True(passport.InLatestSnapshot);
        Assert.Equal(moved, passport.Observations[^1].Path);
        Assert.Equal(Path.Combine(moved, "InkPadAlt.exe"), passport.Observations[^1].Executable);
        Assert.Contains(passport.ConfirmedChanges, c => c.Kind == "CatalogPathChanged");
        Assert.DoesNotContain(passport.Observations[^1].Folders, f => f.Path == cache);
        Assert.True(CollectionHistory.ShowPassport(history, second.Id).InLatestSnapshot);
        Assert.Empty(CollectionHistory.ShowPassport(history, replacement.Id).Observations[^1].Folders);
        var owners = CollectionHistory.FolderAssociations(settings, history);
        Assert.All(owners, owner => Assert.Equal(first.Id.ToString("N"), owner.InstallationId));
        Assert.Contains(owners, owner => owner.InLatestSnapshot && owner.Role == "Settings");
        Assert.Empty(CollectionHistory.FolderAssociations(cache, history));
    }
}

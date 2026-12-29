using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedLibraryTests
{
    [Fact]
    public void FolderCorrectionDoesNotBindToSameSizeSameTimestampReplacement()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("data");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional A"));
        var apps = fixture.PathFor("apps");
        var product = fixture.PathFor("apps/InkPad");
        var data = fixture.PathFor("data");
        var corrections = fixture.FileAt("corrections.json");
        var discovery = ApplicationDiscovery.Discover(new[] { apps });
        FolderLinks.SetCorrection(data, product, corrections, discovery);
        Assert.Equal("Manual", FolderLinks.Inspect(data, discovery, [data], corrections).Ownership);
        var exe = fixture.PathFor("apps/InkPad/InkPad.exe");
        var timestamp = File.GetLastWriteTimeUtc(exe);
        File.WriteAllBytes(exe, Encoding.UTF8.GetBytes("fictional B"));
        File.SetLastWriteTimeUtc(exe, timestamp);
        var replacement = ApplicationDiscovery.Discover(new[] { apps });
        var report = FolderLinks.Inspect(data, replacement, [data], corrections);
        Assert.Equal("UnresolvedCorrection", report.Ownership);
        Assert.Empty(report.Owners);
    }

    [Fact]
    public void ChoicesAndLinksStayWithTheExplicitCopyAcrossRestartMoveAndReplacement()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("first");
        fixture.DirectoryAt("second");
        var first = fixture.PathFor("first");
        var second = fixture.PathFor("second");
        byte[] image = Encoding.UTF8.GetBytes("fictional InkPad A");
        fixture.Write("first/InkPad.exe", image);
        fixture.Write("second/InkPad.exe", image);
        fixture.DirectoryAt("saves");
        fixture.DirectoryAt("cache");
        var saves = fixture.PathFor("saves");
        var cache = fixture.PathFor("cache");
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var a = CatalogStore.Add(catalog, first, "InkPad.exe", "InkPad");
        var b = CatalogStore.Add(catalog, second, "InkPad.exe", "InkPad");
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(a.Sha256, b.Sha256);
        CatalogStore.Edit(catalog, a.Id, new(DisplayName: "InkPad notes", Category: "Editors",
            Tags: ["writing"], Favorite: true, Hidden: true));
        CatalogStore.LinkFolder(catalog, a.Id, saves, "Saves");
        CatalogStore.SetExclusion(catalog, a.Id, cache, true);

        var restored = CatalogStore.Read(catalog);
        var edited = restored.Single(e => e.Id == a.Id);
        Assert.Equal("InkPad notes", edited.DisplayName);
        Assert.Equal("Editors", edited.Category);
        Assert.Equal(["writing"], edited.Tags);
        Assert.True(edited.Favorite);
        Assert.True(edited.Hidden);
        Assert.Contains(edited.Folders, f => f.Path == saves && f.Role == "Saves");
        Assert.Contains(cache, edited.Exclusions);
        var untouched = restored.Single(e => e.Id == b.Id);
        Assert.Null(untouched.DisplayName);
        Assert.False(untouched.Favorite);
        Assert.False(untouched.Hidden);
        Assert.Empty(untouched.Folders);

        var moved = fixture.MoveDirectory("first", "moved");
        Assert.Equal(CatalogStatus.Missing, CatalogStore.Check(edited));
        Assert.Throws<ArgumentException>(() => CatalogStore.Relink(catalog, a.Id, moved, false));
        Assert.Equal(a.Id, CatalogStore.Read(catalog).Single(e => e.Id == a.Id).Id);
        CatalogStore.Relink(catalog, a.Id, moved, true);
        var relinked = CatalogStore.Read(catalog).Single(e => e.Id == a.Id);
        Assert.Equal(moved, relinked.Path);
        Assert.Equal(CatalogStatus.Available, CatalogStore.Check(relinked));
        Assert.Equal(edited.DisplayName, relinked.DisplayName);
        Assert.Contains(relinked.Folders, f => f.Path == saves);
        Assert.Contains(cache, relinked.Exclusions);
        CatalogStore.UnlinkFolder(catalog, a.Id, saves);
        CatalogStore.SetExclusion(catalog, a.Id, cache, false);
        var unlinked = CatalogStore.Read(catalog).Single(e => e.Id == a.Id);
        Assert.Empty(unlinked.Folders);
        Assert.Empty(unlinked.Exclusions);

        // Same length and timestamp, different bytes. Identity must use content.
        var exe = fixture.FileAt("moved/InkPad.exe");
        var timestamp = File.GetLastWriteTimeUtc(exe);
        var replacement = Encoding.UTF8.GetBytes("fictional InkPad B");
        Assert.Equal(image.Length, replacement.Length);
        File.WriteAllBytes(exe, replacement);
        File.SetLastWriteTimeUtc(exe, timestamp);
        Assert.Equal(CatalogStatus.Changed, CatalogStore.Check(unlinked));
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Edit(catalog, a.Id, new(Favorite: false)));
        var newCopy = CatalogStore.Add(catalog, moved, "InkPad.exe", "InkPad");
        Assert.NotEqual(a.Id, newCopy.Id);
        Assert.Null(newCopy.DisplayName);
        Assert.False(newCopy.Favorite);
        Assert.Empty(newCopy.Folders);
        Assert.Equal(CatalogStatus.Available, CatalogStore.Check(untouched));
    }

    [Fact]
    public void RelinkRejectsUnrelatedSameSizeCopyAndDoesNotTransferChoices()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("old");
        fixture.DirectoryAt("unrelated");
        fixture.Write("old/InkPad.exe", Encoding.UTF8.GetBytes("fictional A"));
        fixture.Write("unrelated/InkPad.exe", Encoding.UTF8.GetBytes("fictional B"));
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("old"), "InkPad.exe");
        CatalogStore.Edit(catalog, entry.Id, new(Favorite: true));
        fixture.MoveDirectory("old", "moved");
        var original = File.ReadAllBytes(fixture.PathFor("catalog.json"));
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Relink(catalog, entry.Id,
            fixture.PathFor("unrelated"), true));
        Assert.Equal(original, File.ReadAllBytes(fixture.PathFor("catalog.json")));
    }
}

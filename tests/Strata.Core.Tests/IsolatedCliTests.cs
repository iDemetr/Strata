using System;
using System.Text;
using System.Linq;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedCliTests
{
    [Fact]
    public void CatalogCommandsKeepChoicesOnTheSelectedCopy()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("one");
        fixture.DirectoryAt("two");
        fixture.DirectoryAt("notes");
        fixture.Write("one/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        fixture.Write("one/alternate.exe", Encoding.UTF8.GetBytes("fictional alternate"));
        fixture.Write("two/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var one = fixture.PathFor("one");
        var two = fixture.PathFor("two");
        var notes = fixture.PathFor("notes");
        Assert.True(CatalogCommands.Run(["catalog", "init", catalog]));
        Assert.True(CatalogCommands.Run(["catalog", "add", catalog, one, "InkPad.exe"]));
        Assert.True(CatalogCommands.Run(["catalog", "add", catalog, two, "InkPad.exe"]));
        var id = CatalogStore.Read(catalog).Single(e => e.Path == one).Id;
        var secondId = CatalogStore.Read(catalog).Single(e => e.Path == two).Id;
        Assert.True(CatalogCommands.Run(["catalog", "edit", catalog, id.ToString(), "--name", "Notes",
            "--category", "Editors", "--tag", "writing", "--favorite", "on", "--exe", "alternate.exe"]));
        Assert.True(CatalogCommands.Run(["catalog", "edit", catalog, secondId.ToString(), "--hidden", "on"]));
        Assert.True(CatalogCommands.Run(["catalog", "link", catalog, id.ToString(), notes, "Saves"]));
        Assert.True(CatalogCommands.Run(["catalog", "exclude", catalog, id.ToString(), notes]));
        var entry = CatalogStore.Read(catalog).Single(e => e.Id == id);
        Assert.Equal("Notes", entry.DisplayName);
        Assert.True(entry.Favorite);
        Assert.False(entry.Hidden);
        Assert.Equal("alternate.exe", entry.Executable);
        Assert.Contains(entry.Folders, f => f.Path == notes);
        Assert.True(CatalogStore.IsExcluded(entry, notes));
        Assert.False(CatalogStore.Read(catalog).Single(e => e.Path == two).Favorite);
        Assert.True(CatalogStore.Read(catalog).Single(e => e.Id == secondId).Hidden);
        Assert.True(BrowseCommands.Run(["browse", "--root", fixture.Root, "--catalog", catalog, "--favorites", "--hidden"]));
        var moved = fixture.MoveDirectory("one", "moved");
        Assert.Throws<ArgumentException>(() => CatalogCommands.Run(["catalog", "relink", catalog, id.ToString(), moved]));
        Assert.True(CatalogCommands.Run(["catalog", "relink", catalog, id.ToString(), moved, "--confirm"]));
        Assert.Equal(moved, CatalogStore.Read(catalog).Single(e => e.Id == id).Path);
        Assert.Equal(two, CatalogStore.Read(catalog).Single(e => e.Id == secondId).Path);
        Assert.True(CatalogCommands.Run(["catalog", "unlink", catalog, id.ToString(), notes]));
        Assert.True(CatalogCommands.Run(["catalog", "include", catalog, id.ToString(), notes]));
        entry = CatalogStore.Read(catalog).Single(e => e.Id == id);
        Assert.Empty(entry.Folders);
        Assert.Empty(entry.Exclusions);
    }

    [Fact]
    public void FixtureRejectsEscapesAndAlternateStreams()
    {
        using var fixture = new ConfinedFixture();
        Assert.Throws<System.IO.IOException>(() => fixture.PathFor("../outside"));
        Assert.Throws<System.IO.IOException>(() => fixture.PathFor("file:stream"));
        Assert.Throws<System.IO.IOException>(() => fixture.PathFor(fixture.Root));
        Assert.Throws<System.IO.IOException>(() => fixture.PathFor("child/../outside"));
    }
}

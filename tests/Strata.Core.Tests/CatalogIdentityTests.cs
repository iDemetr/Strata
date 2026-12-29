using System;
using System.IO;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogIdentityTests
{
    [Fact]
    public void ExclusionsAreCopySpecificAndRespectDirectoryBoundaries()
    {
        var root = Path.GetFullPath("fictional");
        var folder = Path.Combine(root, "InkPad", "Cache");
        var first = new CatalogEntry(Guid.NewGuid(), Path.Combine(root, "first"), "app.exe",
            new string('A', 64), "InkPad", null, null, [], true, false) with { Exclusions = [folder] };
        var second = first with { Id = Guid.NewGuid(), Path = Path.Combine(root, "second"), Exclusions = [] };
        Assert.True(CatalogStore.IsExcluded(first, Path.Combine(folder, "nested")));
        Assert.True(CatalogStore.IsExcluded(first, folder));
        Assert.False(CatalogStore.IsExcluded(first, folder + "Extra"));
        Assert.False(CatalogStore.IsExcluded(second, folder));
    }

    [Fact]
    public void RebaseMovesOnlyLinksWithinTheSelectedCopy()
    {
        var root = Path.GetFullPath("fictional");
        var old = Path.Combine(root, "InkPad");
        var next = Path.Combine(root, "NewInkPad");
        var external = Path.Combine(root, "InkPadOther", "Saves");
        Assert.Equal(next, CatalogStore.Rebase(old, old, next));
        Assert.Equal(Path.Combine(next, "Saves"), CatalogStore.Rebase(Path.Combine(old, "Saves"), old, next));
        Assert.Equal(external, CatalogStore.Rebase(external, old, next));
    }

    [Fact]
    public void RelinkRequiresExplicitConfirmationBeforeAccessingFiles()
    {
        Assert.Throws<ArgumentException>(() => CatalogStore.Relink("unused", Guid.NewGuid(), "unused", false));
    }
}

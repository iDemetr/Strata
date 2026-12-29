using System;
using System.IO;
using System.Linq;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataCatalog-");
    private string Catalog => Path.Combine(root.FullName, "catalog.json");

    private string Copy(string name)
    {
        var folder = root.CreateSubdirectory(name).FullName;
        File.WriteAllText(Path.Combine(folder, "app.exe"), "original " + name);
        File.WriteAllText(Path.Combine(folder, "other.exe"), "alternate " + name);
        return folder;
    }

    [Fact]
    public void EditsPersistPerCopyWithoutChangingFiles()
    {
        var first = Copy("first");
        var second = Copy("second");
        CatalogStore.Initialize(Catalog);
        var a = CatalogStore.Add(Catalog, first, "app.exe", "Editor");
        var b = CatalogStore.Add(Catalog, second, "app.exe", "Editor");
        CatalogStore.Edit(Catalog, a.Id, new(DisplayName: "My editor", Category: "Tools",
            Tags: ["writing", "Writing"], ToggleFavorite: true, Hidden: true, Executable: "other.exe"));
        var entries = CatalogStore.Read(Catalog);
        var edited = entries.Single(e => e.Id == a.Id);
        Assert.Equal("Editor", edited.DetectedName);
        Assert.Equal("My editor", edited.DisplayName);
        Assert.Equal("Tools", edited.Category);
        Assert.Equal(["writing"], edited.Tags);
        Assert.True(edited.Favorite);
        Assert.True(edited.Hidden);
        Assert.Equal("other.exe", edited.Executable);
        Assert.Equal(CatalogStatus.Available, CatalogStore.Check(edited));
        Assert.False(entries.Single(e => e.Id == b.Id).Favorite);
        Assert.Equal("original first", File.ReadAllText(Path.Combine(first, "app.exe")));
        Assert.Equal("alternate first", File.ReadAllText(Path.Combine(first, "other.exe")));
        CatalogStore.Edit(Catalog, a.Id, new(ToggleFavorite: true, Hidden: false, Tags: []));
        edited = CatalogStore.Read(Catalog).Single(e => e.Id == a.Id);
        Assert.False(edited.Favorite);
        Assert.False(edited.Hidden);
        Assert.Empty(edited.Tags);
    }

    [Fact]
    public void ReplacementAtSamePathDoesNotInheritMetadata()
    {
        var folder = Copy("copy");
        CatalogStore.Initialize(Catalog);
        var original = CatalogStore.Add(Catalog, folder, "app.exe");
        CatalogStore.Edit(Catalog, original.Id, new(DisplayName: "Old copy", Favorite: true));
        File.WriteAllText(Path.Combine(folder, "app.exe"), "replacement");
        var before = File.ReadAllBytes(Catalog);
        Assert.Equal(CatalogStatus.Changed, CatalogStore.Check(original));
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Edit(Catalog, original.Id, new(Executable: "other.exe")));
        Assert.Equal(before, File.ReadAllBytes(Catalog));
        var replacement = CatalogStore.Add(Catalog, folder, "app.exe");
        Assert.NotEqual(original.Id, replacement.Id);
        Assert.False(replacement.Favorite);
        Assert.Null(replacement.DisplayName);
    }

    [Fact]
    public void InvalidPathsAndExistingFilesArePreserved()
    {
        var folder = Copy("copy");
        CatalogStore.Initialize(Catalog);
        var before = File.ReadAllBytes(Catalog);
        Assert.Throws<IOException>(() => CatalogStore.Initialize(Catalog));
        Assert.Throws<ArgumentException>(() => CatalogStore.Add(Catalog, folder, "../outside.exe"));
        Assert.Throws<ArgumentException>(() => CatalogStore.Add(Catalog, folder, "app.exe:stream"));
        Assert.ThrowsAny<IOException>(() => CatalogStore.Add(Catalog, folder, "missing.exe"));
        Assert.Equal(before, File.ReadAllBytes(Catalog));
        File.WriteAllText(Catalog + ".lock", "foreign lock");
        Assert.Throws<IOException>(() => CatalogStore.Add(Catalog, folder, "app.exe"));
        Assert.Equal("foreign lock", File.ReadAllText(Catalog + ".lock"));
        Assert.Equal(before, File.ReadAllBytes(Catalog));
    }

    [Fact]
    public void InvalidCatalogIsNeverReplaced()
    {
        var folder = Copy("copy");
        File.WriteAllText(Catalog, "{broken");
        Assert.Throws<InvalidDataException>(() => CatalogStore.Add(Catalog, folder, "app.exe"));
        Assert.Equal("{broken", File.ReadAllText(Catalog));
    }

    public void Dispose() => root.Delete(true);
}

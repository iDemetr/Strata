using System;
using System.IO;
using System.Linq;
using CORE.Library;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class OwnershipTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataOwners-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameNamePreservesBothLocations(bool reverse)
    {
        var a = root.CreateSubdirectory(@"Apps\Editor").FullName;
        var b = root.CreateSubdirectory(@"Portable\Editor").FullName;
        var library = AppLibrary.FromApplicationFolders(reverse ? [b, a] : [a, b]);
        Assert.False(library.DeepSearch("Editor", out _));
        var data = root.CreateSubdirectory(@"Data\Editor\Settings");
        var report = FolderInspector.Inspect(data.FullName, library);
        Assert.Equal(new[] { a, b }, report.Owners.Select(o => o.Key));
        Assert.All(report.Owners, o => Assert.Equal("Editor", o.Segment));
    }

    [Fact]
    public void ExactProductBeatsPublisherPrefix()
    {
        var library = new AppLibrary();
        library.Append("EditorStudio", new Namespace("EditorStudio"));
        var editor = new Product("Editor", TypeEntity.Application, "product");
        library.Append(editor.Key, editor);
        Assert.True(library.DeepSearch("editor", out var result));
        Assert.Same(editor, result);
    }

    [Fact]
    public void SharedPublisherDoesNotBecomeAnIndividualProduct()
    {
        var library = new AppLibrary();
        var publisher = new Namespace("ExampleStudio");
        library.Append(publisher.Name, publisher);
        foreach (var name in new[] { "Editor", "Viewer" })
            library.Append(name, new Product(name, TypeEntity.Application, name, publisher));
        var path = root.CreateSubdirectory(@"ExampleStudio\Cache").FullName;
        var owner = Assert.Single(FolderInspector.Inspect(path, library).Owners);
        Assert.Equal("ExampleStudio", owner.Name);
        Assert.Contains("издатель", owner.Reason);
    }

    [Fact]
    public void SimilarNamesAloneDoNotSuggestOwnership()
    {
        var app = root.CreateSubdirectory("EditorPro");
        var data = root.CreateSubdirectory(@"Editor\Settings");
        var library = AppLibrary.FromApplicationFolders([app.FullName]);
        Assert.Empty(FolderInspector.Inspect(data.FullName, library).Owners);
    }

    [Fact]
    public void RepeatedInputAndAliasGiveOneHint()
    {
        var app = root.CreateSubdirectory("Photo Editor");
        var data = root.CreateSubdirectory(@"PhotoEditor\Profiles\Settings");
        var library = AppLibrary.FromApplicationFolders([app.FullName, app.FullName]);
        var owner = Assert.Single(FolderInspector.Inspect(data.FullName, library).Owners);
        Assert.Equal(app.FullName, owner.Key);
        Assert.Contains("псевдоним", owner.Reason);
    }

    public void Dispose() => root.Delete(true);
}

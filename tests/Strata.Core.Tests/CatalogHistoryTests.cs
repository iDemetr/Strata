using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogHistoryTests
{
    private static readonly string Root = @"C:\Fiction\Apps\InkPad";
    private static readonly string Folder = @"C:\Fiction\Data\InkPad";

    private static CatalogEntry Entry(Guid id, string path) =>
        new(id, path, "InkPad.exe", new string('A', 64), "InkPad", null, null, [], false, false)
        {
            Folders = [new(Folder, "Saves")]
        };

    private static InstallationObservation Observation(string path) =>
        new(Guid.NewGuid().ToString("N"), "InkPad", "Application", [path], [])
        {
            PhysicalPath = path,
            MainExecutable = Path.Combine(path, "InkPad.exe")
        };

    [Fact]
    public void ConfirmedCopiesRemainSeparateEvenWithIdenticalEvidence()
    {
        var other = @"C:\Fiction\Apps\InkCopy";
        var first = Entry(Guid.NewGuid(), Root);
        var second = Entry(Guid.NewGuid(), other);
        var results = CollectionHistory.BindCatalog([Observation(Root), Observation(other)],
            [first, second], [], []);
        Assert.Equal(first.Id.ToString("N"), results[0].CatalogId);
        Assert.Equal(second.Id.ToString("N"), results[1].CatalogId);
        Assert.Equal(results[0].CatalogId, results[0].Id);
    }

    [Fact]
    public void AmbiguousCatalogEntriesCannotBindAndExclusionsSuppressFolders()
    {
        var entry = Entry(Guid.NewGuid(), Root);
        var duplicate = Entry(Guid.NewGuid(), Root);
        var ambiguous = Assert.Single(CollectionHistory.BindCatalog([Observation(Root)], [entry, duplicate], [], []));
        Assert.Null(ambiguous.CatalogId);
        entry = entry with { Exclusions = [Folder] };
        var confirmed = Assert.Single(CollectionHistory.BindCatalog([Observation(Root)], [entry], [], []));
        Assert.Empty(confirmed.Folders);
    }

    [Fact]
    public void ReplacementDoesNotReceiveFormerFolders()
    {
        var oldEntry = Entry(Guid.NewGuid(), Root);
        var old = Assert.Single(CollectionHistory.BindCatalog([Observation(Root)], [oldEntry], [], []));
        var replacement = Observation(Root);
        var changes = new List<IdentityChange>();
        var result = Assert.Single(CollectionHistory.BindCatalog([replacement], [], [old], changes));
        Assert.Null(result.CatalogId);
        Assert.Empty(result.Folders);
        Assert.Contains(changes, c => c.Kind == "PossibleReplacement");
    }

    [Fact]
    public void CatalogIdentityMoveRequiresSameExplicitId()
    {
        var entry = Entry(Guid.NewGuid(), Root);
        var old = Assert.Single(CollectionHistory.BindCatalog([Observation(Root)], [entry], [], []));
        var moved = @"C:\Fiction\Apps\InkStudio";
        var changes = new List<IdentityChange>();
        var result = Assert.Single(CollectionHistory.BindCatalog([Observation(moved)],
            [entry with { Path = moved }], [old], changes));
        Assert.Equal(old.Id, result.Id);
        Assert.Contains(changes, c => c.Kind == "CatalogPathChanged");
    }
}

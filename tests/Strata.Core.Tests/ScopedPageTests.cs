using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ScopedPageTests
{
    [Fact]
    public void MissingNestedRootIsReportedOnEveryPageAndCliReadsSavedIndex()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("collection");
        var missing = Path.Combine(root, "missing");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var index = new PathIndexDocument(1, [root, missing],
        [
            new(root, true, null, time, false),
            new(Path.Combine(root, "a.dat"), false, null, time, false, 1),
            new(Path.Combine(root, "b.dat"), false, null, time, false, 2)
        ], [], time);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);
        var page = PathIndex.ScopedPage(database, root, limit: 1, offset: 1);
        Assert.True(page.ScopeObserved);
        Assert.Contains(missing, page.PathGaps);
        Assert.DoesNotContain(root, page.PathGaps);
        Assert.Equal(JsonSerializer.Serialize(PathIndex.ScopedPage(index, root, limit: 1, offset: 1)),
            JsonSerializer.Serialize(page));
        Assert.True(IndexCommands.Run(["index", "page", database, root, "--limit", "1", "--offset", "1"]));
    }

    [Fact]
    public void SqlitePagesMatchMemoryAcrossUnicodeBoundariesAndGaps()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("Луна");
        var child = Path.Combine(root, "Яблоко");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var target = @"Q:\Fiction\Game.exe";
        var index = new PathIndexDocument(1, [root],
        [
            new(root, true, null, time, false),
            new(child, true, null, time, false),
            new(Path.Combine(child, "Élan.lnk"), false, null, time, false, 42)
                { Metadata = new(null, target, null) },
            new(Path.Combine(child, "old.dat"), false, null, time, true, null),
            new(Path.Combine(root, "Яблоко-рядом", "other.dat"), false, null, time, false, 8)
        ], [new(Path.Combine(child, "denied"), "AccessDenied")], time);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);
        foreach (var scope in new[] { root, child.ToUpperInvariant(), Path.Combine(child, "denied"), root + "-other" })
        foreach (var query in new string?[] { null, "éLAN", "missing" })
        foreach (var offset in new[] { 0, 1, 10 })
        {
            var memory = PathIndex.ScopedPage(index, scope, query, 1, offset);
            var sqlite = PathIndex.ScopedPage(database, scope, query, 1, offset);
            Assert.Equal(JsonSerializer.Serialize(memory), JsonSerializer.Serialize(sqlite));
        }
        var link = Assert.Single(PathIndex.ScopedPage(database, child, "éLAN").Entries);
        Assert.Equal(target, Assert.Single(link.Relationships).Target);
        Assert.Equal(42, link.SizeBytes);
        Assert.Equal(1, PathIndex.ScopedPage(database, child, "missing").StaleEntries);
        Assert.Equal(PathIndex.Search(index, "éLAN").Where(e => e.Path.StartsWith(child + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase)), PathIndex.SearchInstallation(database, child, "éLAN", IndexSearchMode.Name).Entries);
        Assert.Equal(JsonSerializer.Serialize(StorageMap.Build(index, child)),
            JsonSerializer.Serialize(PathIndex.ScopedStorageMap(database, child)));
    }
}

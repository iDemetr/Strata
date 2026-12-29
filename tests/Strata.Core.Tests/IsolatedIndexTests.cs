using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedIndexTests
{
    private sealed class StubSource(Dictionary<string, IndexNode[]> listings, HashSet<string> denied) : IPathIndexSource
    {
        public List<string> Calls { get; } = [];
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            Calls.Add(path);
            return denied.Contains(path) ? throw new UnauthorizedAccessException()
                : listings.TryGetValue(path, out var nodes) ? nodes : throw new DirectoryNotFoundException();
        }
    }

    [Fact]
    public void RefusesUnrelatedOrMalformedOutputWithoutChangingIt()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("games");
        fixture.Write("unrelated.json", Encoding.UTF8.GetBytes("{\"other\":true}"));
        fixture.Write("broken.json", Encoding.UTF8.GetBytes("{broken"));
        foreach (var name in new[] { "unrelated.json", "broken.json" })
        {
            var file = fixture.PathFor(name);
            var original = File.ReadAllBytes(file);
            Assert.Throws<InvalidDataException>(() => PathIndex.Refresh(file, [fixture.PathFor("games")]));
            Assert.Equal(original, File.ReadAllBytes(file));
        }
    }

    [Fact]
    public void RedirectsAreNotTraversedAndInvalidChildListingsCannotEscapeTheRoot()
    {
        var root = Path.GetFullPath("fictional-index-root");
        var folder = Path.Combine(root, "redirect");
        var old = Path.Combine(folder, "old.txt");
        var outside = Path.Combine(Path.GetDirectoryName(root)!, "outside.txt");
        var listings = new Dictionary<string, IndexNode[]>(StringComparer.OrdinalIgnoreCase)
        {
            [root] = [new(folder, true, null)],
            [folder] = [new(old, false, null)]
        };
        var source = new StubSource(listings, new(StringComparer.OrdinalIgnoreCase));
        var first = PathIndex.Build([root], source);
        listings[root] = [new(folder, true, null, IsRedirect: true)];
        source.Calls.Clear();
        var redirected = PathIndex.Build([root], source, first);
        Assert.DoesNotContain(folder, source.Calls);
        Assert.True(Assert.Single(PathIndex.Search(redirected, "old.txt")).Stale);
        Assert.Contains(redirected.Issues, i => i.Path == folder && i.Reason == "RedirectSkipped");
        listings[root] = [new(outside, false, null)];
        source.Calls.Clear();
        var invalid = PathIndex.Build([root], source, first);
        Assert.DoesNotContain(invalid.Entries, e => e.Path == outside);
        Assert.DoesNotContain(outside, source.Calls);
        Assert.Contains(invalid.Issues, i => i.Path == root && i.Reason == "ReadFailed");
    }

    [Fact]
    public void IndexCommandsUseOnlyTheSelectedFixtureRoots()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("games");
        fixture.DirectoryAt("documents");
        fixture.Write("games/slot.sav", Encoding.UTF8.GetBytes("fictional save"));
        fixture.Write("documents/notes.txt", Encoding.UTF8.GetBytes("fictional notes"));
        var index = fixture.FileAt("index.json");
        Assert.True(IndexCommands.Run(["index", "build", index, fixture.PathFor("games"),
            "--root", fixture.PathFor("documents")]));
        var before = File.ReadAllBytes(index);
        Assert.True(IndexCommands.Run(["index", "search", index, "slot", "--name",
            "--installation", fixture.PathFor("games")]));
        Assert.True(IndexCommands.Run(["index", "status", index]));
        Assert.Equal(before, File.ReadAllBytes(index));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "search", index, "slot", "--name", "--path"]));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "build", index, fixture.PathFor("games"), "--root"]));
        Assert.Equal(before, File.ReadAllBytes(index));
    }

    [Fact]
    public void DeniedFolderRetainsOnlyItsPreviousEntriesAndNeverTraversesOldPaths()
    {
        var root = Path.GetFullPath("fictional-index-root");
        var folder = Path.Combine(root, "InkPad");
        var save = Path.Combine(folder, "slot.sav");
        var other = Path.Combine(root, "note.txt");
        var listings = new Dictionary<string, IndexNode[]>(StringComparer.OrdinalIgnoreCase)
        {
            [root] = [new(folder, true, null), new(other, false, null)],
            [folder] = [new(save, false, null)]
        };
        var denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source = new StubSource(listings, denied);
        var first = PathIndex.Build([root], source, now: DateTimeOffset.UnixEpoch);
        denied.Add(folder);
        listings[root] = [new(folder, true, null)];
        var second = PathIndex.Build([root], source, first, DateTimeOffset.UnixEpoch.AddDays(1));
        Assert.True(Assert.Single(PathIndex.Search(second, "slot.sav")).Stale);
        Assert.Empty(PathIndex.Search(second, "note.txt"));
        Assert.Contains(second.Issues, i => i.Path == folder && i.Reason == "AccessDenied");
        var scoped = LibraryIndex.SearchInstallation(second, folder, "slot");
        Assert.True(scoped.CoveredByRoot);
        Assert.True(Assert.Single(scoped.Entries).Stale);
        Assert.Single(scoped.Issues);
        var similar = LibraryIndex.SearchInstallation(second, folder + "Extra", "slot");
        Assert.Empty(similar.Entries);
        denied.Clear();
        listings[folder] = [];
        var third = PathIndex.Build([root], source, second, DateTimeOffset.UnixEpoch.AddDays(2));
        Assert.Empty(PathIndex.Search(third, "slot.sav"));
        Assert.Empty(third.Issues);
    }

    [Fact]
    public void RefreshSearchesBothRootsAndPreservesStaleEntriesUntilReconnect()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("games");
        fixture.DirectoryAt("games/StarVoyage");
        fixture.DirectoryAt("games/StarVoyage/Profiles");
        fixture.DirectoryAt("documents");
        fixture.Write("games/StarVoyage/Profiles/slot01.sav", Encoding.UTF8.GetBytes("fictional save"));
        fixture.Write("games/index.json.tmp", Encoding.UTF8.GetBytes("fictional unrelated file"));
        fixture.Write("documents/ordinary.txt", Encoding.UTF8.GetBytes("fictional document"));
        var games = fixture.PathFor("games");
        var documents = fixture.PathFor("documents");
        var index = fixture.FileAt("games/index.json");
        var save = fixture.PathFor("games/StarVoyage/Profiles/slot01.sav");
        var document = fixture.PathFor("documents/ordinary.txt");
        var first = PathIndex.Refresh(index, [games, documents]);
        Assert.Equal(save, Assert.Single(PathIndex.Search(first, "slot01", IndexSearchMode.Name)).Path);
        Assert.Equal(document, Assert.Single(PathIndex.Search(first, "ordinary", IndexSearchMode.Name)).Path);
        Assert.Contains(PathIndex.Search(first, "StarVoyage", IndexSearchMode.Path), e => e.Path == save);
        Assert.DoesNotContain(PathIndex.Search(first, "StarVoyage", IndexSearchMode.Name), e => e.Path == save);
        Assert.DoesNotContain(first.Entries, e => e.Path == index);
        Assert.Contains(first.Entries, e => e.Path == fixture.PathFor("games/index.json.tmp"));
        Assert.Equal(first.Entries.Length, first.Entries.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var loaded = PathIndex.Load(index);
        Assert.Equal(first.Entries.Length, loaded.Entries.Length);

        fixture.MoveDirectory("documents", "offline");
        var offline = PathIndex.Refresh(index, [games, documents]);
        var stale = Assert.Single(PathIndex.Search(offline, "ordinary", IndexSearchMode.Name));
        Assert.True(stale.Stale);
        Assert.Contains(offline.Issues, issue => issue.Path == documents);
        Assert.False(Assert.Single(PathIndex.Search(offline, "slot01", IndexSearchMode.Name)).Stale);
        fixture.MoveDirectory("offline", "documents");
        var reconnected = PathIndex.Refresh(index, [games, documents]);
        Assert.False(Assert.Single(PathIndex.Search(reconnected, "ordinary", IndexSearchMode.Name)).Stale);

        fixture.MoveDirectory("games/StarVoyage/Profiles", "games/StarVoyage/Renamed");
        var moved = PathIndex.Refresh(index, [games, documents]);
        var found = Assert.Single(PathIndex.Search(moved, "slot01", IndexSearchMode.Name));
        Assert.Equal(fixture.PathFor("games/StarVoyage/Renamed/slot01.sav"), found.Path);
        Assert.DoesNotContain(moved.Entries, e => e.Path == save);
        Assert.False(found.Stale);
    }
}

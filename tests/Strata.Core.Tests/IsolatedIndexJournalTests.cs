using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedIndexJournalTests
{
    [Fact]
    public void PersistedCreatesAndDeletesCoverBothRootsButJournalOnlySelectedScope()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("apps/InkPad/Saves");
        fixture.DirectoryAt("other");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var index = fixture.FileAt("index.json");
        var apps = fixture.PathFor("apps");
        var other = fixture.PathFor("other");
        var selected = fixture.PathFor("apps/InkPad");
        var saves = fixture.PathFor("apps/InkPad/Saves");
        CatalogStore.Initialize(catalog);
        var copy = CatalogStore.Add(catalog, selected, "InkPad.exe");
        CatalogStore.LinkFolder(catalog, copy.Id, saves, "Saves");
        CollectionHistory.Update(apps, history, catalog);
        PathIndex.Refresh(index, [apps, other]);
        var originalHistory = File.ReadAllBytes(history);
        var originalCatalog = File.ReadAllBytes(catalog);
        Assert.True(IndexCommands.Run(["index", "journal", "configure", index, "24", selected]));
        var save = fixture.PathFor("apps/InkPad/Saves/new.sav");
        var document = fixture.PathFor("other/new.txt");
        var create = new[]
        {
            new { kind = "create", path = save, node = new { path = save, isDirectory = false, sizeBytes = 10 } },
            new { kind = "create", path = document, node = new { path = document, isDirectory = false, sizeBytes = 20 } }
        };
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        fixture.Write("create.json", JsonSerializer.SerializeToUtf8Bytes(create, options));
        Assert.True(IndexCommands.Run(["index", "apply", index, fixture.PathFor("create.json")]));
        var loaded = PathIndex.Load(index);
        Assert.Equal(save, Assert.Single(PathIndex.Search(loaded, "new.sav")).Path);
        Assert.Equal(document, Assert.Single(PathIndex.Search(loaded, "new.txt")).Path);
        Assert.Equal(save, Assert.Single(PathIndex.ReadJournal(loaded)).Path);
        var deletes = new[] { new { kind = "delete", path = save }, new { kind = "delete", path = document } };
        fixture.Write("delete.json", JsonSerializer.SerializeToUtf8Bytes(deletes, options));
        Assert.True(IndexCommands.Run(["index", "apply", index, fixture.PathFor("delete.json")]));
        loaded = PathIndex.Load(index);
        Assert.Empty(PathIndex.Search(loaded, "new.sav"));
        Assert.Empty(PathIndex.Search(loaded, "new.txt"));
        var journal = PathIndex.ReadJournal(loaded);
        Assert.Equal(2, journal.Length);
        Assert.All(journal, e => Assert.Equal(save, e.Path));
        Assert.DoesNotContain(journal, e => e.Path == document);
        var narrow = PathIndex.ConfigureJournal(loaded, [saves], TimeSpan.FromMinutes(1), loaded.RefreshedUtc);
        Assert.Equal(2, PathIndex.ReadJournal(narrow, loaded.RefreshedUtc).Length);
        var pruned = PathIndex.PruneJournal(narrow, loaded.RefreshedUtc.AddMinutes(1));
        Assert.Empty(PathIndex.ReadJournal(pruned, loaded.RefreshedUtc.AddMinutes(1)));
        PathIndex.Save(index, pruned);
        Assert.Empty(PathIndex.ReadJournal(PathIndex.Load(index), loaded.RefreshedUtc.AddMinutes(1)));
        Assert.Equal(originalHistory, File.ReadAllBytes(history));
        Assert.Equal(originalCatalog, File.ReadAllBytes(catalog));
        Assert.True(CollectionHistory.ShowPassport(history, copy.Id).InLatestSnapshot);
        Assert.True(Assert.Single(CollectionHistory.FolderAssociations(saves, history)).InLatestSnapshot);
    }

    [Fact]
    public void CrossScopeMovesRedactOtherSidesAndExpireWithoutChangingIndexFreshness()
    {
        // These paths are synthetic values. No filesystem source is used.
        var root = Path.GetFullPath("fictional-journal");
        var selected = Path.Combine(root, "selected");
        var other = Path.Combine(root, "other");
        var outgoing = Path.Combine(selected, "out.sav");
        var incoming = Path.Combine(other, "private.txt");
        var outsideDestination = Path.Combine(other, "out.sav");
        var insideDestination = Path.Combine(selected, "in.txt");
        var epoch = DateTimeOffset.UnixEpoch.AddDays(1);
        var index = new PathIndexDocument(1, [root],
            [new(root, true, null, epoch, false), new(selected, true, null, epoch, false),
                new(other, true, null, epoch, false), new(outgoing, false, epoch, epoch, false, 10),
                new(incoming, false, epoch, epoch, false, 20)], [], epoch);
        var configured = PathIndex.ConfigureJournal(index, [selected], TimeSpan.FromHours(1), epoch.AddMinutes(1));
        Assert.Equal(index.RefreshedUtc, configured.RefreshedUtc);
        var updated = PathIndex.Apply(configured,
            [new(IndexChangeKind.Move, outgoing, Destination: outsideDestination),
                new(IndexChangeKind.Move, incoming, Destination: insideDestination)], epoch.AddMinutes(2));
        var journal = PathIndex.ReadJournal(updated, epoch.AddMinutes(2));
        Assert.Equal(2, journal.Length);
        Assert.Contains(journal, e => e.Path == outgoing && e.Destination == null);
        Assert.Contains(journal, e => e.Path == null && e.Destination == insideDestination);
        var serialized = JsonSerializer.Serialize(journal);
        var roundTrip = JsonSerializer.Deserialize<IndexJournalEntry[]>(serialized)!;
        Assert.All(roundTrip.SelectMany(e => new[] { e.Path, e.Destination }),
            p => Assert.False(p?.StartsWith(other, StringComparison.OrdinalIgnoreCase) == true));
        Assert.DoesNotContain(incoming, journal.SelectMany(e => new[] { e.Path, e.Destination }));
        Assert.DoesNotContain(outsideDestination, journal.SelectMany(e => new[] { e.Path, e.Destination }));
        Assert.Empty(PathIndex.ReadJournal(updated, epoch.AddMinutes(62)));
        var pruned = PathIndex.PruneJournal(updated, epoch.AddMinutes(62));
        Assert.Empty(PathIndex.ReadJournal(pruned, epoch.AddMinutes(62)));
        Assert.Equal(updated.RefreshedUtc, pruned.RefreshedUtc);
        var disabled = PathIndex.DisableJournal(updated, epoch.AddMinutes(3));
        Assert.Null(disabled.Journal);
        Assert.Equal(updated.RefreshedUtc, disabled.RefreshedUtc);
        Assert.Equal(updated.Entries.Length, disabled.Entries.Length);
        Assert.Throws<ArgumentException>(() => PathIndex.ConfigureJournal(index,
            [Path.Combine(Path.GetDirectoryName(root)!, "outside")], TimeSpan.FromHours(1), epoch));
    }

    [Fact]
    public void JournalCommandsDoNotModifyFixtureFilesOrHistory()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("other");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        fixture.Write("apps/InkPad/out.sav", Encoding.UTF8.GetBytes("fictional save"));
        fixture.Write("other/private.txt", Encoding.UTF8.GetBytes("fictional private"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var index = fixture.FileAt("index.json");
        var apps = fixture.PathFor("apps");
        var other = fixture.PathFor("other");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CollectionHistory.Update(apps, history, catalog);
        PathIndex.Refresh(index, [apps, other]);
        var catalogBytes = File.ReadAllBytes(catalog);
        var historyBytes = File.ReadAllBytes(history);
        var exe = fixture.PathFor("apps/InkPad/InkPad.exe");
        var exeBytes = File.ReadAllBytes(exe);
        Assert.True(IndexCommands.Run(["index", "journal", "configure", index, "24", apps]));
        var outgoing = fixture.PathFor("apps/InkPad/out.sav");
        var incoming = fixture.PathFor("other/private.txt");
        var outsideDestination = fixture.PathFor("other/out.sav");
        var insideDestination = fixture.PathFor("apps/InkPad/in.txt");
        var events = new object[]
        {
            new { kind = "move", path = outgoing, destination = outsideDestination },
            new { kind = "move", path = incoming, destination = insideDestination }
        };
        fixture.Write("events.json", JsonSerializer.SerializeToUtf8Bytes(events));
        Assert.True(IndexCommands.Run(["index", "apply", index, fixture.PathFor("events.json")]));
        var saved = PathIndex.Load(index);
        var journal = PathIndex.ReadJournal(saved);
        Assert.Equal(2, journal.Length);
        Assert.DoesNotContain(journal, e => e.Path == incoming || e.Destination == outsideDestination);
        Assert.True(IndexCommands.Run(["index", "journal", "list", index]));
        Assert.True(IndexCommands.Run(["index", "journal", "prune", index]));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "journal", "disable", index]));
        Assert.True(IndexCommands.Run(["index", "journal", "disable", index, "--confirm"]));
        Assert.Null(PathIndex.Load(index).Journal);
        Assert.Equal(catalogBytes, File.ReadAllBytes(catalog));
        Assert.Equal(historyBytes, File.ReadAllBytes(history));
        Assert.Equal(exeBytes, File.ReadAllBytes(exe));
        Assert.True(CollectionHistory.ShowPassport(history, entry.Id).InLatestSnapshot);
        Assert.True(File.Exists(outgoing));
        Assert.True(File.Exists(incoming));
    }
}

using CORE.Indexing;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SqliteDeltaTests
{
    [Theory]
    [InlineData("delete")]
    [InlineData("move-source")]
    [InlineData("move-destination")]
    public void JournalAncestorChangesRejectEntireBatch(string operation)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var parent = Path.Combine(root, "parent");
        var selected = Path.Combine(parent, "selected");
        var target = Path.Combine(root, "target");
        var source = Path.Combine(root, "source");
        var first = Path.Combine(root, "first.txt");
        var time = DateTimeOffset.UtcNow.AddMinutes(-5);
        var initial = new PathIndexDocument(1, [root],
        [
            new(root, true, null, time, false),
            new(parent, true, null, time, false),
            new(selected, true, null, time, false),
            new(source, true, null, time, false)
        ], [], time);
        initial = PathIndex.ConfigureJournal(initial, [selected, Path.Combine(target, "selected")],
            TimeSpan.FromDays(2), time);
        initial = initial with { Journal = initial.Journal! with
        {
            Entries = [new(time, IndexChangeKind.Modify, selected, null)]
        } };
        PathIndex.WriteDatabase(db, initial, null);
        var before = PathIndex.ReadDatabase(db, out var revision);
        IndexChange change = operation switch
        {
            "delete" => new(IndexChangeKind.Delete, parent),
            "move-source" => new(IndexChangeKind.Move, parent, Destination: Path.Combine(root, "renamed")),
            _ => new(IndexChangeKind.Move, source, Destination: target)
        };
        IndexChange[] batch = [new(IndexChangeKind.Create, first, new(first, false, null)), change];
        Assert.Throws<InvalidOperationException>(() => PathIndex.Apply(initial, batch, time.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(() => PathIndex.ApplyDatabase(db, batch, time.AddMinutes(1), revision));
        var after = PathIndex.ReadDatabase(db, out var afterRevision);
        Assert.Equal(revision, afterRevision);
        Assert.Equal(before.Entries, after.Entries);
        Assert.Equal(before.Issues, after.Issues);
        Assert.Equal(before.Journal!.Entries, after.Journal!.Entries);
        Assert.Equal(before.RefreshedUtc, after.RefreshedUtc);
    }

    [Fact]
    public void JournalExactRootAndUnrelatedSiblingRemainAllowed()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("fictional");
        var selected = Path.Combine(root, "selected");
        var sibling = Path.Combine(root, "sibling");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var initial = new PathIndexDocument(1, [root],
        [
            new(root, true, null, time, false),
            new(selected, true, null, time, false),
            new(sibling, true, null, time, false)
        ], [], time);
        initial = PathIndex.ConfigureJournal(initial, [selected], TimeSpan.FromDays(2), time);
        var result = PathIndex.Apply(initial,
            [new(IndexChangeKind.Delete, sibling), new(IndexChangeKind.Delete, selected)], time.AddMinutes(1));
        var entry = Assert.Single(result.Journal!.Entries);
        Assert.Equal(selected, entry.Path);
    }

    [Fact]
    public void CliApplyPersistsChangesWithoutChangingUnrelatedRows()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var file = Path.Combine(root, "new.txt");
        var other = Path.Combine(root, "other.txt");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var untouched = new IndexEntry(other, false, null, time, false, 17);
        PathIndex.WriteDatabase(db, new(1, [root],
            [new(root, true, null, time, false), untouched], [], time), null);
        var json = JsonSerializer.Serialize(new[]
        {
            new { kind = "create", path = file, node = new { path = file, isDirectory = false, sizeBytes = 3 } },
            new { kind = "modify", path = file, node = new { path = file, isDirectory = false, sizeBytes = 9 } }
        });
        fixture.Write("events.json", Encoding.UTF8.GetBytes(json));
        Assert.True(IndexChangeCommands.Run(["index", "apply", db, fixture.PathFor("events.json")]));
        var saved = PathIndex.ReadDatabase(db, out _);
        Assert.Equal(9L, saved.Entries.Single(e => e.Path == file).SizeBytes);
        Assert.Equal(untouched, saved.Entries.Single(e => e.Path == other));
    }

    [Fact]
    public void CreateAndModifyMatchOracleWhileDeniedAncestorRejectsChanges()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var denied = Path.Combine(root, "denied");
        var file = Path.Combine(root, "new.txt");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var initial = new PathIndexDocument(1, [root],
            [new(root, true, null, time, false), new(denied, true, null, time, false)],
            [new(denied, "AccessDenied")], time);
        PathIndex.WriteDatabase(db, initial, null);
        IndexChange[] changes =
        [
            new(IndexChangeKind.Create, file, new(file, false, null, SizeBytes: 2)),
            new(IndexChangeKind.Modify, file, new(file, false, null, SizeBytes: 5))
        ];
        var expected = PathIndex.Apply(initial, changes, time.AddMinutes(1));
        var summary = PathIndex.ApplyDatabase(db, changes, time.AddMinutes(1));
        Assert.Equal(2, summary.AppliedChanges);
        Assert.Equal(expected.Entries, PathIndex.ReadDatabase(db, out var revision).Entries);
        var blocked = Path.Combine(denied, "blocked.txt");
        Assert.Throws<InvalidOperationException>(() => PathIndex.ApplyDatabase(db,
            [new(IndexChangeKind.Create, blocked, new(blocked, false, null))], time.AddMinutes(2)));
        Assert.Throws<ArgumentException>(() => PathIndex.ApplyDatabase(db,
            [new(IndexChangeKind.Create, "relative", new("relative", false, null))], time.AddMinutes(2)));
        _ = PathIndex.ReadDatabase(db, out var afterRevision);
        Assert.Equal(revision, afterRevision);
    }

    [Fact]
    public void ScopedUpdatesMatchInMemoryOracleAcrossOverlappingMovesAndOffline()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var folder = Path.Combine(root, "folder");
        var child = Path.Combine(folder, "child.txt");
        var renamed = Path.Combine(root, "renamed");
        var childMoved = Path.Combine(renamed, "CHILD.txt");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var initial = new PathIndexDocument(1, [root],
        [
            new(root, true, null, time, false),
            new(folder, true, null, time, false),
            new(child, false, null, time, false, 12),
            new(Path.Combine(root, "unrelated.txt"), false, null, time, false, 8)
        ], [], time);
        initial = PathIndex.ConfigureJournal(initial, [root], TimeSpan.FromDays(2), time);
        PathIndex.WriteDatabase(db, initial, null);
        var changes = new IndexChange[]
        {
            new(IndexChangeKind.Move, folder, Destination: renamed),
            new(IndexChangeKind.Move, Path.Combine(renamed, "child.txt"), Destination: childMoved),
            new(IndexChangeKind.Modify, childMoved, new(childMoved, false, null, SizeBytes: 19)),
            new(IndexChangeKind.Offline, renamed)
        };
        var at = time.AddMinutes(1);
        var expected = PathIndex.Apply(initial, changes, at);
        var summary = PathIndex.ApplyDatabase(db, changes, at);
        var actual = PathIndex.ReadDatabase(db, out var revision);
        Assert.Equal(summary.Revision, revision);
        Assert.Equal(expected.Entries, actual.Entries);
        Assert.Equal(expected.Issues, actual.Issues);
        Assert.Equal(expected.Journal!.Entries, actual.Journal!.Entries);
        Assert.Equal(expected.RefreshedUtc, actual.RefreshedUtc);
    }

    [Fact]
    public void RejectedBatchAndStaleRevisionLeaveDatabaseUnchanged()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var file = Path.Combine(root, "new.txt");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        var initial = new PathIndexDocument(1, [root], [new(root, true, null, time, false)], [], time);
        PathIndex.WriteDatabase(db, initial, null);
        var before = PathIndex.ReadDatabase(db, out var revision);
        Assert.Throws<InvalidOperationException>(() => PathIndex.ApplyDatabase(db,
        [
            new(IndexChangeKind.Create, file, new(file, false, null, SizeBytes: 2)),
            new(IndexChangeKind.Delete, Path.Combine(root, "missing"))
        ], time.AddMinutes(1), revision));
        Assert.Throws<IOException>(() => PathIndex.ApplyDatabase(db,
            [new(IndexChangeKind.Create, file, new(file, false, null))], time.AddMinutes(1), "stale"));
        var after = PathIndex.ReadDatabase(db, out var afterRevision);
        Assert.Equal(revision, afterRevision);
        Assert.Equal(before.Entries, after.Entries);
        Assert.Equal(before.Issues, after.Issues);
    }
}

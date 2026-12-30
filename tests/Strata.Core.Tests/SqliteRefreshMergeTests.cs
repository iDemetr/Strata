using CORE.Indexing;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

public sealed class SqliteRefreshMergeTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void RefreshPreservesExactRowsAcrossOrderingAndChanges(bool sortedPrevious, bool sortedNext)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        IndexEntry Row(string name, long size = 1) => new(Path.Combine(root, name), false, Time, Time, false, size);
        IndexEntry[] old = [Row("0"), Row("b"), Row("d"), Row("f"), Row("h"), Row("j"), Row("z")];
        IndexEntry[] updated =
        [
            Row("a"), Row("D"), Row("e"), Row("F"), Row("h", 9), Row("k")
        ];
        var initial = new PathIndexDocument(1, [root], old, [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        previous = previous with { Entries = sortedPrevious ? old : old.Reverse().ToArray() };
        var next = initial with
        {
            Entries = sortedNext ? updated : updated.Reverse().ToArray(),
            RefreshedUtc = Time.AddMinutes(1)
        };
        PathIndex.WriteDatabase(db, next, revision, previous);
        var actual = PathIndex.ReadDatabase(db, out var newRevision);
        Assert.NotEqual(revision, newRevision);
        Assert.Equal(next.RefreshedUtc, actual.RefreshedUtc);
        Assert.Equal(updated, actual.Entries);
    }

    [Fact]
    public void RefreshDeletesAdjacentPrefixAndUnicodePathsAndUpdatesAllSeenTimes()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var names = new[] { "a", "a.txt", "a0", "ab", "é", "é.txt", "Ω", "Ж" };
        var rows = names.Select(name => new IndexEntry(Path.Combine(root, name), false, Time, Time, false)).ToArray();
        var initial = new PathIndexDocument(1, [root], rows, [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        var seen = Time.AddMinutes(1);
        var expected = new[] { rows[2], rows[3], rows[5], rows[7] }
            .Select(row => row with { LastSeenUtc = seen })
            .OrderBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var next = initial with { Entries = expected, RefreshedUtc = seen };
        PathIndex.WriteDatabase(db, next, revision, previous);
        var actual = PathIndex.ReadDatabase(db, out _);
        Assert.Equal(expected, actual.Entries);
        Assert.Equal(seen, actual.RefreshedUtc);
    }

    [Fact]
    public void EmptyNextDeletesEveryRow()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var initial = new PathIndexDocument(1, [root],
            [new(Path.Combine(root, "a"), false, Time, Time, false)], [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        PathIndex.WriteDatabase(db, initial with { Entries = [] }, revision, previous);
        Assert.Empty(PathIndex.ReadDatabase(db, out _).Entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateNextPathsLeaveSavedDatabaseUnchanged(bool differentCase)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var row = new IndexEntry(Path.Combine(root, "item"), false, Time, Time, false);
        var initial = new PathIndexDocument(1, [root], [row], [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        var duplicate = differentCase ? row with { Path = Path.Combine(root, "ITEM") } : row;
        var next = initial with { Entries = [row, duplicate], RefreshedUtc = Time.AddMinutes(1) };
        Assert.Throws<InvalidDataException>(() => PathIndex.WriteDatabase(db, next, revision, previous));
        var actual = PathIndex.ReadDatabase(db, out var actualRevision);
        Assert.Equal(revision, actualRevision);
        Assert.Equal(previous.Entries, actual.Entries);
        Assert.Equal(previous.RefreshedUtc, actual.RefreshedUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReportAllocationsForSortedRefresh(bool updateSeenTimes)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var entries = Enumerable.Range(0, 32768)
            .Select(i => new IndexEntry(Path.Combine(root, $"item{i:D5}"), false, Time, Time, false, 1))
            .ToArray();
        var initial = new PathIndexDocument(1, [root], entries, [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        var seen = Time.AddMinutes(1);
        var expected = updateSeenTimes
            ? previous.Entries.Select(row => row with { LastSeenUtc = seen }).ToArray()
            : previous.Entries;
        var next = previous with { Entries = expected, RefreshedUtc = seen };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        PathIndex.WriteDatabase(db, next, revision, previous);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        clock.Stop();
        output.WriteLine($"32768 sorted rows, update seen times: {updateSeenTimes}, allocated bytes: {allocated}, elapsed: {clock.Elapsed}");
        var actual = PathIndex.ReadDatabase(db, out var newRevision);
        Assert.NotEqual(revision, newRevision);
        Assert.Equal(next.Version, actual.Version);
        Assert.Equal(next.Roots, actual.Roots);
        Assert.Equal(next.Issues, actual.Issues);
        Assert.Equal(next.RefreshedUtc, actual.RefreshedUtc);
        Assert.Equal(expected, actual.Entries);
    }
}

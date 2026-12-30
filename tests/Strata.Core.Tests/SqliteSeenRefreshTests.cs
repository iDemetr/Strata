using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SqliteSeenRefreshTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);

    [Fact]
    public void SortedRefreshPreservesExactRowsAcrossSeenRunsAndOtherChanges()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        IndexEntry Row(string name) => new(Path.Combine(root, name), false, Time, Time, false, 1);
        IndexEntry[] old =
        [
            Row("a"), Row("a.txt"), Row("b"), Row("c.exe"), Row("d"), Row("e"),
            Row("f"), Row("g") with { Stale = true }, Row("h") with { Stale = true },
            Row("é"), Row("é.txt"), Row("Ω"), Row("Ж")
        ];
        old = old.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var initial = new PathIndexDocument(1, [root], old, [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        var seen = Time.AddMinutes(1);
        IndexEntry Find(string name) => old.Single(e => e.Path == Path.Combine(root, name));
        IndexEntry[] expected =
        [
            Find("a") with { LastSeenUtc = seen },
            Find("a.txt") with { LastSeenUtc = seen },
            Row("aa") with { LastSeenUtc = seen },
            Find("c.exe") with { LastSeenUtc = seen, Metadata = new(null, null, "PeEmpty") },
            Find("d") with { LastSeenUtc = seen, SizeBytes = 9 },
            Find("e") with { Path = Path.Combine(root, "E"), LastSeenUtc = seen },
            Find("f") with { Stale = true },
            Find("g") with { Stale = false, LastSeenUtc = seen },
            Find("h"),
            Find("é") with { LastSeenUtc = seen },
            Find("é.txt") with { LastSeenUtc = Time.AddSeconds(30) },
            Find("Ω"),
            Find("Ж") with { LastSeenUtc = seen }
        ];
        expected = expected.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var next = initial with { Entries = expected, RefreshedUtc = seen };
        PathIndex.WriteDatabase(db, next, revision, previous);
        var actual = PathIndex.ReadDatabase(db, out var actualRevision);
        Assert.NotEqual(revision, actualRevision);
        Assert.Equal(expected, actual.Entries);
        Assert.Equal(seen, actual.RefreshedUtc);
    }

    [Fact]
    public void CancelAfterFirstSeenChangeRollsBackRowsAndRevision()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        IndexEntry[] rows =
        [
            new(Path.Combine(root, "a"), false, Time, Time, false, 1),
            new(Path.Combine(root, "b"), false, Time, Time, false, 2)
        ];
        var initial = new PathIndexDocument(1, [root], rows, [], Time);
        PathIndex.WriteDatabase(db, initial, null);
        var previous = PathIndex.ReadDatabase(db, out var revision);
        var seen = Time.AddMinutes(1);
        var next = initial with
        {
            Entries = rows.Select(e => e with { LastSeenUtc = seen }).ToArray(),
            RefreshedUtc = seen
        };
        using var cancellation = new CancellationTokenSource();
        var progress = new IndexBuildProgress(p =>
        {
            if (p.SavedEntries == 1) cancellation.Cancel();
        }, cancellation.Token);
        Assert.Throws<OperationCanceledException>(() => PathIndex.WriteDatabase(db, next, revision, previous, progress));
        var actual = PathIndex.ReadDatabase(db, out var actualRevision);
        Assert.Equal(revision, actualRevision);
        Assert.Equal(previous.Entries, actual.Entries);
        Assert.Equal(previous.RefreshedUtc, actual.RefreshedUtc);
    }
}

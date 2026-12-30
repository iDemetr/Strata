using System.Text.Json;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class UnknownStorageTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private static readonly string Root = @"Q:\Fiction\Луна";
    private static string At(string relative) => Path.Combine(Root, relative);
    private static IndexEntry File(string relative, long? size, bool stale = false) =>
        new(At(relative), false, null, Time, stale, size);

    private static PathIndexDocument Example() => new(1, [Root, At("A")],
    [
        new(Root, true, null, Time, false),
        new(At("A"), true, null, Time, false),
        new(At("A\\nested"), true, null, Time, false),
        File("direct.dat", 4),
        File("A\\one.dat", 9),
        File("A\\nested\\unknown.dat", null),
        File("A\\old.dat", 7, true),
        File("A\\zero.dat", 0),
        File("B\\two.dat", 9),
        File("B\\old.dat", null, true),
        File("B\\known.exe", 1000),
        File("B\\notes.txt", 1000),
        File("A-near\\item.dat", 3),
        new(At("denied"), true, null, Time, false)
    ], [new(At("denied"), "AccessDenied"), new(At("redirect"), "RedirectSkipped")], Time);

    [Fact]
    public void GroupsUnknownRolesOnceAndKeepsFreshStaleAndUnknownSizesSeparate()
    {
        var report = PathIndex.UnknownStorage(Example(), Root, 10);
        Assert.Equal("WithinSelectedRoot", report.Scope);
        Assert.Equal(Root, report.RequestedPath);
        Assert.Equal(Time, report.RefreshedUtc);
        Assert.Equal(10, report.Limit);
        Assert.Equal(new UnknownCounts(6, 25, 1), report.Totals.Fresh);
        Assert.Equal(new UnknownCounts(2, 7, 1), report.Totals.Stale);
        Assert.Equal(0, report.OmittedBuckets);
        Assert.Equal(new UnknownCounts(0, 0, 0), report.Omitted.Fresh);
        Assert.Equal(4, report.Buckets.Length);
        Assert.Equal(At("A"), report.Buckets[0].Path);
        Assert.Equal(At("B"), report.Buckets[1].Path);
        Assert.Equal(new UnknownCounts(3, 9, 1), report.Buckets[0].Totals.Fresh);
        Assert.Equal(new UnknownCounts(1, 7, 0), report.Buckets[0].Totals.Stale);
        Assert.Equal(new UnknownCounts(1, 0, 1), report.Buckets[1].Totals.Stale);
        var direct = Assert.Single(report.Buckets, b => b.Direct);
        Assert.Equal(Root, direct.Path);
        Assert.Equal(new UnknownCounts(1, 4, 0), direct.Totals.Fresh);
        Assert.Contains(report.Issues, i => i.Path == At("denied") && i.Reason == "AccessDenied");
        Assert.Contains(At("denied"), report.PathGaps);
        Assert.Contains(At("redirect"), report.PathGaps);
    }

    [Fact]
    public void LimitIncludesDirectBucketAndOmittedCountersReconcile()
    {
        var report = PathIndex.UnknownStorage(Example(), Root, 1);
        Assert.Equal(At("A"), Assert.Single(report.Buckets).Path);
        Assert.Equal(3, report.OmittedBuckets);
        Assert.Equal(new UnknownCounts(3, 16, 0), report.Omitted.Fresh);
        Assert.Equal(new UnknownCounts(1, 0, 1), report.Omitted.Stale);
        var directFirst = new PathIndexDocument(1, [Root],
        [
            new(Root, true, null, Time, false),
            File("direct.dat", 20), File("A\\other.dat", 9)
        ], [], Time);
        var limited = PathIndex.UnknownStorage(directFirst, Root, 1);
        Assert.True(Assert.Single(limited.Buckets).Direct);
        Assert.Equal(1, limited.OmittedBuckets);
        Assert.Equal(new UnknownCounts(1, 9, 0), limited.Omitted.Fresh);
    }

    [Fact]
    public void ScopesRespectBoundariesAndDoNotInventGapContents()
    {
        var report = PathIndex.UnknownStorage(Example(), At("a"), 10);
        Assert.Equal(new UnknownCounts(3, 9, 1), report.Totals.Fresh);
        Assert.Equal(new UnknownCounts(1, 7, 0), report.Totals.Stale);
        Assert.DoesNotContain(report.PathGaps, p => p.Equals(At("denied"), StringComparison.OrdinalIgnoreCase));
        var denied = PathIndex.UnknownStorage(Example(), At("denied"), 10);
        Assert.Empty(denied.Buckets);
        Assert.Equal(new UnknownCounts(0, 0, 0), denied.Totals.Fresh);
        Assert.Contains(At("denied"), denied.PathGaps);
        var outside = PathIndex.UnknownStorage(Example(), Root + "-other", 10);
        Assert.Equal("OutsideSelectedRoots", outside.Scope);
        Assert.Empty(outside.Buckets);
        Assert.Empty(outside.Issues);
        Assert.Contains(Root + "-other", outside.PathGaps);
    }

    [Fact]
    public void ReportsUnobservedNestedRootsAndGroupsMixedCaseIndependentlyOfOrder()
    {
        var nestedRoot = At("unobserved");
        var document = new PathIndexDocument(1, [Root, nestedRoot],
        [
            new(Root, true, null, Time, false),
            File("Alpha\\one.dat", 5),
            File("alpha\\two.dat", 7)
        ], [], Time);
        var reversed = document with { Entries = document.Entries.Reverse().ToArray() };
        var report = PathIndex.UnknownStorage(document, Root, 10);
        var bucket = Assert.Single(report.Buckets);
        Assert.Equal(At("Alpha"), bucket.Path);
        Assert.Equal(new UnknownCounts(2, 12, 0), bucket.Totals.Fresh);
        Assert.Contains(nestedRoot, report.PathGaps);
        Assert.Contains(nestedRoot, PathIndex.Coverage(document, Root).PathGaps);
        Assert.Equal(JsonSerializer.Serialize(report),
            JsonSerializer.Serialize(PathIndex.UnknownStorage(reversed, Root, 10)));
    }

    [Fact]
    public void SqliteMatchesMemoryForUnicodeCaseAndScopedQueries()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("Луна");
        var a = Path.Combine(root, "Яблоко");
        var document = new PathIndexDocument(1, [root, a],
        [
            new(root, true, null, Time, false),
            new(a, true, null, Time, false),
            new(Path.Combine(a, "one.dat"), false, null, Time, false, 9),
            new(Path.Combine(a, "old.dat"), false, null, Time, true),
            new(Path.Combine(root, "direct.dat"), false, null, Time, false, 4),
            new(Path.Combine(root, "Яблоко-рядом", "other.dat"), false, null, Time, false, 30)
        ], [new(Path.Combine(root, "denied"), "AccessDenied")], Time);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, document, null);
        foreach (var scope in new[] { root, root.ToUpperInvariant(), a.ToUpperInvariant(),
                     Path.Combine(root, "denied"), root + "-other" })
        {
            var memory = PathIndex.UnknownStorage(document, scope, 1);
            var sqlite = PathIndex.UnknownStorage(database, scope, 1);
            Assert.Equal(JsonSerializer.Serialize(memory), JsonSerializer.Serialize(sqlite));
        }
    }

    [Fact]
    public void RejectsInvalidLimitsAndFileOrRelativeScopes()
    {
        var document = Example();
        Assert.ThrowsAny<ArgumentException>(() => PathIndex.UnknownStorage(document, Root, 0));
        Assert.ThrowsAny<ArgumentException>(() => PathIndex.UnknownStorage(document, Root, -1));
        Assert.ThrowsAny<ArgumentException>(() => PathIndex.UnknownStorage(document, "relative", 1));
        Assert.ThrowsAny<ArgumentException>(() => PathIndex.UnknownStorage(document, At("direct.dat"), 1));
    }
}

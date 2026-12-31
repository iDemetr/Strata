using System;
using System.Linq;
using System.Text.Json;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedLaunchBatchTests
{
    private const string Root = @"Q:\Fiction";
    private const string Orbit = Root + @"\Orbit";
    private const string Bin = Orbit + @"\bin";
    private const string Architecture = Bin + @"\x64";
    private const string Peer = Orbit + @"\x86";
    private const string Stale = Root + @"\Stale";
    private const string Incomplete = Root + @"\Incomplete";
    private const string Blocked = Root + @"\Blocked";
    private const string Links = @"R:\FictionLinks";
    private const string Exe = Orbit + @"\Orbit.exe";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static IndexEntry Directory(string path, bool stale = false) => new(path, true, null, Now, stale);
    private static IndexEntry File(string path, IndexMetadata? metadata = null, bool stale = false) =>
        new(path, false, Now, Now, stale) { Metadata = metadata };

    private static PathIndexDocument Example() => new(1, [Root, Links],
    [
        Directory(Root), Directory(Links), Directory(Orbit), Directory(Bin), Directory(Architecture),
        Directory(Peer), Directory(Stale), Directory(Incomplete), Directory(Blocked),
        File(Exe, new(new("Orbit", "Fiction", "Orbit.exe", "1.0", null), null, null)),
        File(Orbit + @"\unins000.exe"),
        File(Architecture + @"\Orbit.exe"),
        File(Peer + @"\Orbit.exe"),
        File(Stale + @"\Stale.exe", stale: true),
        File(Incomplete + @"\Incomplete.exe"),
        File(Incomplete + @"\bin\Incomplete.exe"),
        File(Blocked + @"\Blocked.exe"),
        File(Links + @"\Orbit.lnk", new(null, Exe, null))
    ], [new(Blocked, "AccessDenied")], Now);

    [Fact]
    public void BatchMatchesIndividualRecommendationsAndFailures()
    {
        var index = Example();
        var results = IndexedRecognition.RecommendAll(index);
        var folders = results.Select(r => r.Folder).ToArray();
        Assert.Equal(folders.OrderBy(p => p, StringComparer.OrdinalIgnoreCase), folders);
        Assert.Equal(folders.Length, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var expected in new[] { Orbit, Architecture, Peer, Stale, Incomplete, Blocked })
            Assert.Contains(expected, folders);

        foreach (var result in results)
        {
            try
            {
                var single = IndexedRecognition.Recommend(index, result.Folder);
                Assert.Null(result.Blocked);
                Assert.Equal(JsonSerializer.Serialize(single), JsonSerializer.Serialize(result.Recommendation));
            }
            catch (InvalidOperationException exception)
            {
                Assert.Null(result.Recommendation);
                Assert.Equal(exception.Message, result.Blocked);
            }
            catch (ArgumentException exception)
            {
                Assert.Null(result.Recommendation);
                Assert.Equal(exception.Message, result.Blocked);
            }
        }
        Assert.NotNull(Assert.Single(results, r => r.Folder == Stale).Blocked);
        Assert.NotNull(Assert.Single(results, r => r.Folder == Incomplete).Blocked);
        Assert.NotNull(Assert.Single(results, r => r.Folder == Blocked).Blocked);
    }

    [Fact]
    public void AdditionalFoldersAreDeduplicatedAndInputOrderDoesNotChangeResults()
    {
        var index = Example();
        var additional = new[] { Orbit, Orbit.ToLowerInvariant(), Root + @"\Absent" };
        var first = IndexedRecognition.RecommendAll(index, additional);
        var second = IndexedRecognition.RecommendAll(index, additional.Reverse());
        Assert.Single(first, r => StringComparer.OrdinalIgnoreCase.Equals(r.Folder, Orbit));
        var absent = Assert.Single(first, r => r.Folder == Root + @"\Absent");
        Assert.Null(absent.Recommendation);
        Assert.NotNull(absent.Blocked);
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
        Assert.Equal(first.Select(r => r.Folder), IndexedRecognition.RecommendAll(
            index with { Entries = index.Entries.Reverse().ToArray() }, additional).Select(r => r.Folder));
    }

    [Fact]
    public void ExtraParentSeesNestedExecutableAndStaleNonExecutableInSnapshotOrder()
    {
        var index = Example();
        index = index with { Entries = [Directory(Root), Directory(Orbit), Directory(Bin),
            Directory(Architecture), File(Architecture + @"\Orbit.exe")] };
        Assert.DoesNotContain(IndexedRecognition.RecommendAll(index), r => r.Folder == Orbit);
        var parent = Assert.Single(IndexedRecognition.RecommendAll(index, [Orbit]), r => r.Folder == Orbit);
        Assert.Single(parent.Recommendation!.Alternatives);
        Assert.Equal(JsonSerializer.Serialize(IndexedRecognition.Recommend(index, Orbit)),
            JsonSerializer.Serialize(parent.Recommendation));

        index = index with { Entries = [File(Bin + @"\obsolete.dat", stale: true),
            Directory(Root, stale: true), .. index.Entries.Skip(1)] };
        var error = Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(index, Orbit));
        Assert.Equal(error.Message, Assert.Single(IndexedRecognition.RecommendAll(index, [Orbit]),
            r => r.Folder == Orbit).Blocked);
    }

    [Fact]
    public void SavedAliasUsesTheSameRecommendationAsAnIndividualRequest()
    {
        const string aliasRoot = @"S:\Fiction";
        const string alias = aliasRoot + @"\Orbit";
        var index = Example() with
        {
            AllVolumes = true,
            Topology = new(Now, [
                new("programs", [Root, aliasRoot], Root, true, Now, null),
                new("links", [Links], Links, true, Now, null)
            ], [])
        };
        var result = Assert.Single(IndexedRecognition.RecommendAll(index, [alias]), r => r.Folder == alias);
        Assert.Null(result.Blocked);
        Assert.Equal(JsonSerializer.Serialize(IndexedRecognition.Recommend(index, alias)),
            JsonSerializer.Serialize(result.Recommendation));
    }
}

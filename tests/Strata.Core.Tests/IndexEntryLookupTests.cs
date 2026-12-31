using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexEntryLookupTests
{
    private static IndexEntry Entry(string path) =>
        new(path, false, null, DateTimeOffset.UnixEpoch, false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindsEntriesInSortedAndReversedInput(bool reversed)
    {
        IndexEntry[] entries = [Entry("A"), Entry("b"), Entry("C")];
        if (reversed) Array.Reverse(entries);
        var lookup = new PathIndex.EntryLookup(entries);

        foreach (var entry in entries)
        {
            var path = entry.Path.ToLowerInvariant();
            Assert.True(lookup.TryGetValue(path, out var found));
            Assert.Same(entry, found);
            Assert.Same(entry, lookup[path]);
        }

        foreach (var path in new[] { "", "aa", "z" })
            Assert.False(lookup.TryGetValue(path, out _));
    }

    [Fact]
    public void EmptyInputHasNoEntries()
    {
        var lookup = new PathIndex.EntryLookup([]);
        Assert.False(lookup.TryGetValue("missing", out _));
        Assert.Throws<KeyNotFoundException>(() => lookup["missing"]);
    }

    [Theory]
    [InlineData("A", "a")]
    [InlineData("b", "B")]
    public void RejectsCaseInsensitiveDuplicates(string first, string second)
    {
        Assert.Throws<ArgumentException>(() => new PathIndex.EntryLookup([Entry(first), Entry(second)]));
    }
}

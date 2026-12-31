using System.Text.Json;
using CORE.Indexing;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ScopedFreshnessTests
{
    [Fact]
    public void FreshnessFiltersBeforePagingWithoutChangingScopeEvidence()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("collection");
        var scope = Path.Combine(root, "product");
        var missing = Path.Combine(scope, "missing-root");
        var denied = Path.Combine(scope, "denied");
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var gap = new MonitorGap(scope, now.AddMinutes(-2), now, "SourceUnavailable");
        var index = new PathIndexDocument(1, [root, missing],
        [
            new(root, true, null, now, false),
            new(scope, true, null, now, true),
            new(Path.Combine(scope, "a-match.dat"), false, null, now, false),
            new(Path.Combine(scope, "b-match.dat"), false, null, now, true),
            new(Path.Combine(scope, "c-match.dat"), false, null, now, false),
            new(Path.Combine(scope, "d-match.dat"), false, null, now, true),
            new(Path.Combine(root, "product-other", "match.dat"), false, null, now, true)
        ], [new(denied, "AccessDenied")], now)
        {
            MonitorCheckpointUtc = now,
            MonitorGaps = [gap, new(Path.Combine(root, "other"), now.AddMinutes(-1), now, "SourceUnavailable")]
        };
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);

        foreach (var freshness in new[] { IndexFreshness.All, IndexFreshness.Fresh, IndexFreshness.Stale })
        foreach (var query in new string?[] { null, "MATCH", "absent" })
        foreach (var offset in new[] { 0, 1, 2, 20 })
        {
            var memory = PathIndex.ScopedPage(index, scope, query, 1, offset, freshness);
            var sqlite = PathIndex.ScopedPage(database, scope, query, 1, offset, freshness);
            Assert.Equal(JsonSerializer.Serialize(memory), JsonSerializer.Serialize(sqlite));
            Assert.Equal(freshness, sqlite.Freshness);
            Assert.Equal("WithinSelectedRoot", sqlite.Coverage);
            Assert.Equal(3L, sqlite.StaleEntries); // Two stale files and the stale scope.
            Assert.True(sqlite.ScopeObserved);
            Assert.DoesNotContain(scope, sqlite.PathGaps);
            Assert.Contains(missing, sqlite.PathGaps);
            Assert.Contains(denied, sqlite.PathGaps);
            Assert.Equal(gap, Assert.Single(sqlite.MonitorGaps));

            var expected = index.Entries.Where(e => e.Path == scope || e.Path.StartsWith(scope + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                .Where(e => freshness == IndexFreshness.All || e.Stale == (freshness == IndexFreshness.Stale))
                .Where(e => query == null || e.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            Assert.Equal(expected.LongLength, sqlite.Total);
            Assert.Equal(expected.Skip(offset).Take(1).Select(e => e.Path), sqlite.Entries.Select(e => e.Path));
            Assert.Equal(expected.Length > offset + sqlite.Entries.Length, sqlite.Truncated);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => PathIndex.ScopedPage(index, scope, freshness: (IndexFreshness)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => PathIndex.ScopedPage(database, scope, freshness: (IndexFreshness)99));
        Assert.True(IndexCommands.Run(["index", "page", database, scope, "--freshness", "stale", "--limit", "1"]));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "page", database, scope, "--freshness", "1"]));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "page", database, scope,
            "--freshness", "all", "--freshness", "fresh"]));
    }
}

using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallationSearchCoverageTests
{
    [Fact]
    public void EmptySearchRetainsScopedCoverageEvidence()
    {
        using var fixture = new ConfinedFixture();
        const string root = @"Q:\Fiction";
        const string scope = @"Q:\Fiction\Suite";
        const string missing = @"Q:\Fiction\Suite\Missing";
        const string denied = @"Q:\Fiction\Suite\Denied";
        const string unrelated = @"Q:\Fiction\SuiteExtra";
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var gap = new MonitorGap(scope, now, now.AddMinutes(1), "EventOverflow");
        var index = new PathIndexDocument(1, [root, missing],
        [
            new(root, true, null, now, false),
            new(scope, true, null, now, false),
            new(scope + @"\old.dat", false, null, now, true, 12),
            new(unrelated, true, null, now, false),
            new(unrelated + @"\other.dat", false, null, now, true, 8)
        ], [new(denied, "AccessDenied"), new(unrelated, "AccessDenied")], now)
        {
            MonitorCheckpointUtc = now.AddMinutes(1),
            MonitorGaps = [gap, new(unrelated, now, now.AddMinutes(1), "SourceUnavailable")]
        };
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);

        foreach (var result in new[]
        {
            LibraryIndex.SearchInstallation(index, scope, "no-match"),
            PathIndex.SearchInstallation(database, scope, "no-match", IndexSearchMode.Name)
        })
        {
            Assert.Empty(result.Entries);
            Assert.True(result.CoveredByRoot);
            Assert.Equal("WithinSelectedRoot", result.Coverage);
            Assert.True(result.ScopeObserved);
            Assert.Equal(now, result.RefreshedUtc);
            Assert.Equal(1L, result.StaleEntries);
            Assert.Contains(missing, result.PathGaps);
            Assert.Contains(denied, result.PathGaps);
            Assert.DoesNotContain(unrelated, result.PathGaps);
            Assert.Equal(denied, Assert.Single(result.Issues).Path);
            Assert.Equal(gap, Assert.Single(result.MonitorGaps));
        }
    }

    [Fact]
    public void MissingScopeAndPartiallySelectedRootsRemainVisible()
    {
        using var fixture = new ConfinedFixture();
        const string selected = @"Q:\Fiction\Selected";
        const string absent = @"Q:\Fiction\Selected\Absent";
        const string parent = @"Q:\Fiction";
        const string outside = @"R:\Elsewhere";
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var index = new PathIndexDocument(1, [selected],
            [new(selected, true, null, now, false)], [], now);
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);
        foreach (var (scope, coverage, expectedGap) in new[]
        {
            (absent, "WithinSelectedRoot", absent),
            (parent, "Partial", parent),
            (outside, "OutsideSelectedRoots", outside)
        })
        foreach (var result in new[]
        {
            LibraryIndex.SearchInstallation(index, scope, "no-match"),
            PathIndex.SearchInstallation(database, scope, "no-match", IndexSearchMode.Name)
        })
        {
            Assert.Empty(result.Entries);
            Assert.Equal(coverage, result.Coverage);
            Assert.False(result.ScopeObserved);
            Assert.Equal(0L, result.StaleEntries);
            Assert.Contains(expectedGap, result.PathGaps);
            Assert.Empty(result.MonitorGaps);
        }
    }
}

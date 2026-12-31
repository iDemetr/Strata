using CORE.Indexing;
using CORE.Library;
using System.Text.Json;
using Xunit;

namespace Strata.Core.Tests;

public sealed class VolumeCoverageTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private const string A = @"Q:\";
    private const string B = @"R:\";
    private const string Mount = @"Q:\Fiction\Mounted";

    private sealed class Volumes(VolumeObservation[] volumes, params string[] failures) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(volumes, failures);
    }

    private sealed class Listings : IPathIndexSource
    {
        public readonly Dictionary<string, IndexNode[]> Nodes = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Reads = [];
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            Reads.Add(path);
            return Nodes.TryGetValue(path, out var nodes) ? nodes : throw new UnauthorizedAccessException();
        }
    }

    [Fact]
    public void AliasesAndNestedMountsAreNotTraversedTwice()
    {
        var fiction = @"Q:\Fiction";
        var file = @"R:\portable.exe";
        var source = new Listings();
        source.Nodes[A] = [new(fiction, true, null)];
        source.Nodes[fiction] = [new(Mount, true, null, true)];
        source.Nodes[B] = [new(file, false, Now, SizeBytes: 7)];
        var volumes = new Volumes([new("first", [A]), new("second", [Mount, B])]);
        var index = PathIndex.BuildAllVolumes(volumes, source, now: Now);
        Assert.Equal(1, source.Reads.Count(p => p == B));
        Assert.DoesNotContain(Mount, source.Reads);
        Assert.Single(index.Entries, e => e.Path == file);
        Assert.Contains(index.Topology!.Volumes, v => v.Identity == "second" && v.Mounts.Contains(Mount));
        Assert.Equal(7, PathIndex.Coverage(index).Totals.Fresh.KnownBytes);
    }

    [Fact]
    public void MissingVolumeIsStaleAndReturningVolumeCanRefresh()
    {
        var file = @"Q:\portable.exe";
        var source = new Listings();
        source.Nodes[A] = [new(file, false, Now, SizeBytes: 11)];
        var first = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, now: Now);
        var offline = PathIndex.BuildAllVolumes(new Volumes([], "EnumerationFailed"), source, first, Now.AddMinutes(1));
        Assert.True(offline.Entries.Single(e => e.Path == file).Stale);
        Assert.Contains("EnumerationFailed", PathIndex.Coverage(offline).Topology!.Failures);
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("offline.sqlite");
        PathIndex.WriteDatabase(db, offline, null);
        var search = PathIndex.SearchInstallation(db, A, "not-found", IndexSearchMode.Name);
        Assert.Empty(search.Entries);
        Assert.True(search.ScopeObserved);
        Assert.Equal(offline.Entries.LongCount(e => e.Stale), search.StaleEntries);
        Assert.Contains(A, search.PathGaps);
        var returned = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, offline, Now.AddMinutes(2));
        Assert.False(returned.Entries.Single(e => e.Path == file).Stale);
        var refreshed = LibraryIndex.SearchInstallation(returned, A, "not-found");
        Assert.Empty(refreshed.PathGaps);
        Assert.Equal(0L, refreshed.StaleEntries);
    }

    [Fact]
    public void ReusedDriveLetterDoesNotInheritOldFiles()
    {
        var file = @"Q:\old.exe";
        var source = new Listings();
        source.Nodes[A] = [new(file, false, Now, SizeBytes: 5)];
        var first = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, now: Now);
        source.Nodes.Remove(A);
        using var fixture = new ConfinedFixture();
        var path = fixture.FileAt("previous.sqlite");
        PathIndex.WriteDatabase(path, first, null);
        Assert.Throws<InvalidOperationException>(() =>
            PathIndex.BuildAllVolumes(new Volumes([new("replacement", [A])]), source, first, Now.AddMinutes(1)));
        Assert.Contains(PathIndex.ReadDatabase(path, out _).Entries, e => e.Path == file);
    }

    [Fact]
    public void LegacyVolumeIndexCannotBeReplacedAfterDeniedDiscovery()
    {
        var file = @"Q:\old.exe";
        var source = new Listings();
        source.Nodes[A] = [new(file, false, Now, SizeBytes: 5)];
        var legacy = new PathIndexDocument(1, [A], [new(file, false, Now, Now, false, 5)], [], Now)
            { AllVolumes = true };
        using var fixture = new ConfinedFixture();
        var path = fixture.FileAt("legacy.sqlite");
        PathIndex.WriteDatabase(path, legacy, null);
        source.Nodes.Clear();
        Assert.Throws<InvalidOperationException>(() =>
            PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, legacy, Now.AddMinutes(1)));
        Assert.Contains(PathIndex.ReadDatabase(path, out _).Entries, e => e.Path == file);
    }

    [Fact]
    public void SecondaryMountDoesNotBelongToParentVolume()
    {
        var source = new Listings();
        source.Nodes[A] = [new(@"Q:\Fiction", true, null)];
        source.Nodes[@"Q:\Fiction"] = [new(Mount, true, null, true)];
        source.Nodes[B] = [new(@"R:\save.dat", false, Now, SizeBytes: 1)];
        var first = PathIndex.BuildAllVolumes(new Volumes([new("parent", [A]), new("child", [B, Mount])]),
            source, now: Now);
        first = PathIndex.ConfigureJournal(first, [Mount], TimeSpan.FromDays(1), Now);
        Assert.Throws<InvalidOperationException>(() => PathIndex.BuildAllVolumes(
            new Volumes([new("parent", [A]), new("child", [B]), new("replacement", [Mount])]),
            source, first, Now.AddMinutes(1)));
    }

    [Fact]
    public void FailedMountEnumerationRetainsKnownPathsAsUnavailable()
    {
        var file = @"Q:\old.dat";
        var source = new Listings();
        source.Nodes[A] = [new(file, false, Now, SizeBytes: 2)];
        var first = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, now: Now);
        var failed = PathIndex.BuildAllVolumes(new Volumes([new("first", [], false, "MountEnumerationFailed")],
            "MountEnumerationFailed"), source, first, Now.AddMinutes(1));
        Assert.True(failed.Entries.Single(e => e.Path == file).Stale);
        Assert.False(failed.Topology!.Volumes.Single().Available);
    }

    [Fact]
    public void ExplicitSelectionDoesNotExpandAndUnknownScopeIsVisible()
    {
        var root = @"Q:\Apps";
        var source = new Listings();
        source.Nodes[root] = [];
        var index = PathIndex.Build([root], source, now: Now);
        Assert.Equal("OutsideSelectedRoots", PathIndex.Coverage(index, @"Q:\Portable").Scope);
        Assert.Equal("Partial", PathIndex.Coverage(index, A).Scope);
        Assert.Null(index.Topology);
        Assert.All(source.Reads, p => Assert.Equal(root, p));
    }

    [Fact]
    public void NestedOnlyMountAndUnusualDataAreObservedAfterPriorityRoots()
    {
        var users = @"Q:\Users";
        var profile = @"Q:\Users\Fiction";
        var unusual = @"Q:\Portable";
        var fiction = @"Q:\Fiction";
        var personal = @"Q:\Users\Fiction\notes.txt";
        var portable = @"Q:\Portable\editor.exe";
        var mounted = Path.Combine(Mount, "save.dat");
        var source = new Listings();
        source.Nodes[A] = [new(unusual, true, null), new(fiction, true, null), new(users, true, null)];
        source.Nodes[users] = [new(profile, true, null)];
        source.Nodes[profile] = [new(personal, false, Now, SizeBytes: 3)];
        source.Nodes[unusual] = [new(portable, false, Now, SizeBytes: 7)];
        source.Nodes[fiction] = [new(Mount, true, null, true)];
        source.Nodes[Mount] = [new(mounted, false, Now, SizeBytes: 11)];
        var index = PathIndex.BuildAllVolumes(new Volumes([new("first", [A]), new("mounted", [Mount])]),
            source, now: Now);
        Assert.Contains(index.Entries, e => e.Path == personal);
        Assert.Contains(index.Entries, e => e.Path == portable);
        Assert.Contains(index.Entries, e => e.Path == mounted);
        Assert.Equal(1, source.Reads.Count(p => p == Mount));
        Assert.True(source.Reads.IndexOf(profile) < source.Reads.IndexOf(unusual));
        Assert.Empty(index.Issues);
    }

    [Fact]
    public void TopologySurvivesDatabaseRoundTrip()
    {
        using var fixture = new ConfinedFixture();
        var source = new Listings();
        source.Nodes[A] = [new(@"Q:\editor.exe", false, Now, SizeBytes: 8)];
        var index = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])], "OtherVolumeUnavailable"),
            source, now: Now);
        var path = fixture.FileAt("volumes.sqlite");
        PathIndex.WriteDatabase(path, index, null);
        var loaded = PathIndex.ReadDatabase(path, out _);
        var report = PathIndex.Coverage(path);
        Assert.Equal(index.Topology!.EnumeratedUtc, loaded.Topology!.EnumeratedUtc);
        Assert.Equal(index.Topology.Volumes.Single().Identity, loaded.Topology.Volumes.Single().Identity);
        Assert.Equal(index.Topology.Volumes.Single().Mounts, loaded.Topology.Volumes.Single().Mounts);
        Assert.Contains("OtherVolumeUnavailable", report.Topology!.Failures);
    }

    [Fact]
    public void SavedMountScopesResolveToIndexedPathsAcrossFormats()
    {
        const string nested = @"R:\Inner";
        const string nestedRoot = @"S:\";
        const string work = @"R:\Work";
        const string denied = @"R:\Work\Denied";
        const string aliasWork = @"Q:\Fiction\Mounted\Work";
        const string nestedAlias = @"Q:\Fiction\Mounted\Inner";
        const string deep = @"S:\Deep";
        var source = new Listings();
        source.Nodes[A] = [new(@"Q:\Fiction", true, null)];
        source.Nodes[@"Q:\Fiction"] = [new(Mount, true, null, true)];
        source.Nodes[B] = [new(work, true, null), new(nested, true, null, true),
            new(@"R:\WorkExtra", true, null)];
        source.Nodes[work] = [new(@"R:\Work\a.dat", false, Now, SizeBytes: 3),
            new(denied, true, null)];
        source.Nodes[denied] = [new(@"R:\Work\Denied\old.dat", false, Now, SizeBytes: 7)];
        source.Nodes[@"R:\WorkExtra"] = [new(@"R:\WorkExtra\other.dat", false, Now, SizeBytes: 101)];
        source.Nodes[nestedRoot] = [new(deep, true, null)];
        source.Nodes[deep] = [new(@"S:\Deep\nested.dat", false, Now, SizeBytes: 11)];
        var volumes = new Volumes([new("parent", [A]), new("child", [B, Mount]),
            new("nested", [nestedRoot, nested])]);
        var first = PathIndex.BuildAllVolumes(volumes, source, now: Now);
        source.Nodes.Remove(denied);
        var partial = PathIndex.BuildAllVolumes(volumes, source, first, Now.AddMinutes(1));
        var offline = PathIndex.BuildAllVolumes(new Volumes([new("parent", [A])]), source,
            partial, Now.AddMinutes(2));
        using var fixture = new ConfinedFixture();
        foreach (var (name, index) in new[] { ("partial", partial), ("offline", offline) })
        {
            var database = fixture.FileAt(name + ".sqlite");
            PathIndex.WriteDatabase(database, index, null);
            fixture.Write(name + ".json", JsonSerializer.SerializeToUtf8Bytes(
                new { Format = "Strata.PathIndex", Index = index }));
            var json = fixture.PathFor(name + ".json");
            var memoryPage = PathIndex.ScopedPage(index, aliasWork);
            Assert.Equal(work, memoryPage.Scope);
            Assert.Equal(4, memoryPage.Total);
            var memoryCoverage = PathIndex.Coverage(index, aliasWork);
            Assert.Equal(aliasWork, memoryCoverage.RequestedPath);
            Assert.Equal(work, memoryCoverage.ResolvedPath);
            Assert.Null(PathIndex.Coverage(index, work).ResolvedPath);
            Assert.Equal(10, memoryCoverage.Totals.Fresh.KnownBytes + memoryCoverage.Totals.Stale.KnownBytes);
            var memoryUnknown = PathIndex.UnknownStorage(index, aliasWork, 10);
            Assert.Equal(aliasWork, memoryUnknown.RequestedPath);
            Assert.Equal(work, memoryUnknown.ResolvedPath);
            Assert.Null(PathIndex.UnknownStorage(index, work, 10).ResolvedPath);
            Assert.Equal(10, memoryUnknown.Totals.Fresh.KnownBytes + memoryUnknown.Totals.Stale.KnownBytes);
            var memorySearch = LibraryIndex.SearchInstallation(index, aliasWork, ".dat", IndexSearchMode.Name);
            Assert.Equal(work, memorySearch.Scope);
            Assert.True(memorySearch.CoveredByRoot);
            Assert.Equal(2, memorySearch.Entries.Length);
            var memoryMap = StorageMap.Build(index, aliasWork);
            Assert.Equal(work, memoryMap.Scope);
            Assert.True(memoryMap.CoveredByRoot);
            Assert.Equal(10, memoryMap.TotalKnownBytes);
            foreach (var file in new[] { database, json })
            {
                var page = PathIndex.ScopedPage(file, aliasWork);
                Assert.Equal(work, page.Scope);
                Assert.Equal(JsonSerializer.Serialize(memoryPage), JsonSerializer.Serialize(page));
                Assert.True(page.CoveredByRoot);
                Assert.True(page.ScopeObserved);
                Assert.Equal(4, page.Total);
                Assert.Equal(name == "offline" ? 4 : 1, page.StaleEntries);
                Assert.Contains(name == "offline" ? B : denied, page.PathGaps);
                Assert.Contains(page.Entries, e => e.Path == @"R:\Work\a.dat");
                Assert.DoesNotContain(page.Entries, e => e.Path.StartsWith(@"Q:\", StringComparison.OrdinalIgnoreCase));
                var coverage = PathIndex.Coverage(file, aliasWork);
                Assert.Equal(JsonSerializer.Serialize(memoryCoverage), JsonSerializer.Serialize(coverage));
                Assert.Equal(aliasWork, coverage.RequestedPath);
                Assert.Equal(name == "offline" ? 0 : 3, coverage.Totals.Fresh.KnownBytes);
                Assert.Equal(name == "offline" ? 10 : 7, coverage.Totals.Stale.KnownBytes);
                Assert.Contains(name == "offline" ? B : denied, coverage.PathGaps);
                var unknown = PathIndex.UnknownStorage(file, aliasWork, 10);
                Assert.Equal(JsonSerializer.Serialize(memoryUnknown), JsonSerializer.Serialize(unknown));
                Assert.Equal(aliasWork, unknown.RequestedPath);
                Assert.Equal(10, unknown.Totals.Fresh.KnownBytes + unknown.Totals.Stale.KnownBytes);
                Assert.Contains(unknown.Buckets, b => b.Path == work && b.Direct);
                Assert.Contains(name == "offline" ? B : denied, unknown.PathGaps);
                var search = PathIndex.SearchInstallation(file, aliasWork, ".dat", IndexSearchMode.Name);
                Assert.True(search.CoveredByRoot);
                Assert.Equal(2, search.Entries.Length);
                Assert.Contains(search.Issues, i => i.Path == denied || i.Path == B);
                var map = PathIndex.ScopedStorageMap(file, aliasWork);
                Assert.True(map.CoveredByRoot);
                Assert.Equal(10, map.TotalKnownBytes);
                Assert.Equal(2, map.Files);
                Assert.Contains(map.Directories, d => d.Path == work);

                var nestedPage = PathIndex.ScopedPage(file, Path.Combine(nestedAlias, "Deep"));
                Assert.Contains(nestedPage.Entries, e => e.Path == @"S:\Deep\nested.dat");
                Assert.Single(nestedPage.Entries, e => !e.IsDirectory);
                Assert.Equal(11, PathIndex.Coverage(file, nestedAlias).Totals.Fresh.KnownBytes +
                    PathIndex.Coverage(file, nestedAlias).Totals.Stale.KnownBytes);
                var near = PathIndex.ScopedPage(file, @"Q:\Fiction\MountedExtra");
                Assert.DoesNotContain(near.Entries, e => e.Path.StartsWith(work, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(near.PathGaps, p => p == denied);
            }
        }
    }

    [Fact]
    public void ReassignedMountUsesOnlyTheNewSnapshotVolume()
    {
        var source = new Listings();
        source.Nodes[A] = [new(@"Q:\Fiction", true, null)];
        source.Nodes[@"Q:\Fiction"] = [new(Mount, true, null, true)];
        source.Nodes[B] = [new(@"R:\Work", true, null)];
        source.Nodes[@"R:\Work"] = [new(@"R:\Work\old.dat", false, Now, SizeBytes: 7)];
        var before = PathIndex.BuildAllVolumes(new Volumes([new("parent", [A]), new("old", [B, Mount])]),
            source, now: Now);
        const string scope = @"Q:\Fiction\Mounted\Work";
        Assert.Contains(LibraryIndex.SearchInstallation(before, scope, ".dat").Entries,
            e => e.Path == @"R:\Work\old.dat");

        var replacement = new Listings();
        replacement.Nodes[A] = [new(@"Q:\Fiction", true, null)];
        replacement.Nodes[@"Q:\Fiction"] = [new(Mount, true, null, true)];
        replacement.Nodes[Mount] = [new(scope, true, null)];
        replacement.Nodes[scope] = [new(@"Q:\Fiction\Mounted\Work\new.dat", false, Now, SizeBytes: 13)];
        // A separate snapshot avoids refreshing an index whose old mount was reassigned.
        var after = PathIndex.BuildAllVolumes(new Volumes([new("parent", [A]), new("replacement", [Mount])]),
            replacement, now: Now.AddMinutes(1));
        var search = LibraryIndex.SearchInstallation(after, scope, ".dat");
        Assert.Equal(@"Q:\Fiction\Mounted\Work\new.dat", Assert.Single(search.Entries).Path);
        Assert.DoesNotContain(after.Entries, e => e.Path == @"R:\Work\old.dat");
        var coverage = PathIndex.Coverage(after, scope);
        Assert.Null(coverage.ResolvedPath);
        Assert.Equal(13, coverage.Totals.Fresh.KnownBytes);
        Assert.Equal(13, StorageMap.Build(after, scope).TotalKnownBytes);
    }

    [Fact]
    public void SelectedRootsDoNotResolveSavedMountAliases()
    {
        var source = new Listings();
        source.Nodes[B] = [new(@"R:\a.dat", false, Now, SizeBytes: 3)];
        var index = PathIndex.Build([B], source, now: Now);
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("selected.sqlite");
        PathIndex.WriteDatabase(database, index, null);
        var page = PathIndex.ScopedPage(database, Mount);
        Assert.False(page.CoveredByRoot);
        Assert.Empty(page.Entries);
        Assert.Contains(Mount, page.PathGaps);
        Assert.Equal("OutsideSelectedRoots", PathIndex.Coverage(database, Mount).Scope);
        Assert.Empty(PathIndex.SearchInstallation(database, Mount, "", IndexSearchMode.Name).Entries);
        Assert.Equal(0, PathIndex.ScopedStorageMap(database, Mount).Files);
    }
}

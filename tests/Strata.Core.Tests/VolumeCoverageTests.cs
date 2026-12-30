using CORE.Indexing;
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
        var returned = PathIndex.BuildAllVolumes(new Volumes([new("first", [A])]), source, offline, Now.AddMinutes(2));
        Assert.False(returned.Entries.Single(e => e.Path == file).Stale);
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
}

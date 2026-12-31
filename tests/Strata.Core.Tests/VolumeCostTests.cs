using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class VolumeCostTests
{
    private sealed class Volumes(params VolumeObservation[] volumes) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(volumes, []);
    }

    private sealed class Listing(Func<string, IReadOnlyList<IndexNode>> read) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => read(path);
    }

    [Fact]
    public void RebasePreservesUnavailableFilesAndRejectsReusedMountOwnership()
    {
        const string oldRoot = @"Q:\";
        const string newRoot = @"R:\";
        var first = PathIndex.BuildAllVolumes(
            new Volumes(new VolumeObservation("fiction-a", [oldRoot])),
            new Listing(p => p == oldRoot ? [new(Path.Combine(p, "file.dat"), false, null)] : []));
        var refreshed = PathIndex.BuildAllVolumes(
            new Volumes(new VolumeObservation("fiction-a", [newRoot], false),
                new VolumeObservation("fiction-b", [oldRoot])),
            new Listing(p => p == oldRoot ? [] : throw new InvalidOperationException()), first);
        var file = Assert.Single(refreshed.Entries, e => !e.IsDirectory);
        Assert.Equal(Path.Combine(newRoot, "file.dat"), file.Path);
        Assert.True(file.Stale);
        Assert.DoesNotContain(refreshed.Entries, e => e.Path == Path.Combine(oldRoot, "file.dat"));
    }

    [Fact]
    public void UnavailableNestedMountCannotFallBackToItsParent()
    {
        var source = new PathIndex.VerifiedVolumeSource(new([
            new("parent", [@"Q:\"]), new("nested", [@"Q:\Mount"], false)
        ], []), new Listing(_ => throw new InvalidOperationException()), (_, _) => true);
        Assert.Throws<DriveNotFoundException>(() => source.ReadDirectory(@"Q:\Mount\Apps"));
    }

    [Theory]
    [InlineData(@"\\?\Volume{12e43db3-b26a-4805-8ac3-ff9b72b91d10}\")]
    [InlineData(@"network:\\fictional\share")]
    public void MountReassignedDuringListingPreservesTheLastVerifiedObservation(string identity)
    {
        const string root = @"Q:\";
        var volumes = new Volumes(new VolumeObservation(identity, [root]));
        var available = true;
        var changeDuringRead = false;
        var reads = 0;
        var source = new PathIndex.VerifiedVolumeSource(volumes.Enumerate(DateTimeOffset.UtcNow),
            new Listing(path =>
            {
                reads++;
                Assert.Equal(identity.StartsWith("network:") ? root : identity, path);
                if (changeDuringRead) available = false;
                return [new(Path.Combine(path, changeDuringRead ? "replacement.exe" : "original.exe"), false, null)];
            }), (mount, owner) => mount == root && owner == identity && available);

        var first = PathIndex.BuildAllVolumes(volumes, source);
        Assert.Contains(first.Entries, e => e.Path == @"Q:\original.exe" && !e.Stale);
        changeDuringRead = true;
        var second = PathIndex.BuildAllVolumes(volumes, source, first);
        Assert.Contains(second.Entries, e => e.Path == @"Q:\original.exe" && e.Stale);
        Assert.DoesNotContain(second.Entries, e => e.Path == @"Q:\replacement.exe");
        Assert.Contains(second.Issues, i => i.Path == root && i.Reason == "VolumeUnavailable");
        Assert.Throws<DriveNotFoundException>(() => source.ReadDirectory(root));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void ExcludesOnlyDatabaseAndRecognizedSidecars()
    {
        const string root = @"Q:\";
        var output = Path.Combine(root, "index.db");
        string[] names = ["index.db", "index.db.lock", "index.db-journal", "index.db-wal",
            "index.db-shm", "index.db.0123456789abcdef0123456789abcdef.tmp",
            "index.db-wax", "index.db.0123456789abcdef0123456789abcdeg.tmp", "index.db.txt"];
        var result = PathIndex.Build([root], new Listing(_ =>
            names.Select(n => new IndexNode(Path.Combine(root, n), false, null)).ToArray()),
            excludedPath: output);
        Assert.Equal(3, result.Entries.Count(e => !e.IsDirectory));
        foreach (var name in names.Skip(6))
            Assert.Contains(result.Entries, e => e.Path == Path.Combine(root, name));
    }
}

using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class VolumeCostTests
{
    private sealed class CancellingListing(string root, CancellationTokenSource cancellation)
        : IReadOnlyList<IndexNode>
    {
        public int Count => 100_000;
        public int ReadCount { get; private set; }
        public IndexNode this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
                if (++ReadCount == 17) cancellation.Cancel();
                return new(Path.Combine(root, $"file{index}.dat"), false, null);
            }
        }

        public IEnumerator<IndexNode> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Volumes(params VolumeObservation[] volumes) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(volumes, []);
    }

    private sealed class Listing(Func<string, IReadOnlyList<IndexNode>> read) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => read(path);
    }

    [Fact]
    public void CancellationInterruptsValidationOfLargeDirectory()
    {
        const string root = @"Q:\";
        using var cancellation = new CancellationTokenSource();
        var children = new CancellingListing(root, cancellation);
        Assert.Throws<OperationCanceledException>(() => PathIndex.Build([root], new Listing(_ => children),
            null, null, null, null, cancellation.Token));
        Assert.InRange(children.ReadCount, 17, 1025);
    }

    [Theory]
    [InlineData(@"Q:\Windows\SoftwareDistribution\Download\8c00d6ee5bca4a7bbbc0049ae0fca123\amd64_microsoft-windows-example_31bf3856ad364e35_10.0.26100.1_none_123456789abcdef0~31bf3856ad364e35\file.dll")]
    [InlineData(@"Q:\LongName~Example\file.dat")]
    [InlineData(@"Q:\Folder\LongName~Example.dat")]
    [InlineData(@"Q:\LongName~Example\Other~LongName\file.dat")]
    public void PlainLongTildePathsAvoidNormalizationOnWindows(string path)
    {
        Assert.Equal(OperatingSystem.IsWindows(), PathIndex.IsPlainLongTildePath(path));
    }

    [Theory]
    [InlineData(@"Q:\SHORT~1\LongName~Example\file.dat")]
    [InlineData(@"Q:\LongName~Example\SHORT~1.DAT")]
    [InlineData(@"\\server\share\LongName~Example")]
    [InlineData(@"Q:\LongName~Example\file.")]
    [InlineData(@"Q:\LongName~Example\")]
    [InlineData(@"Q:\LongName~Example\\file.dat")]
    [InlineData(@"Q:\LongName~Example\file:stream")]
    [InlineData(@"Q:\LongName~Example\..\file.dat")]
    [InlineData(@"Q:\LongName~Example\.\file.dat")]
    [InlineData(@"Q:\LongName~Example\NUL.txt")]
    [InlineData(@"Q:\LongName~Example\COM1")]
    public void AmbiguousOrMalformedTildePathsRequireNormalValidation(string path)
    {
        Assert.False(PathIndex.IsPlainLongTildePath(path));
    }

    [Theory]
    [InlineData(@"LongName~Example\file.dat")]
    [InlineData(@"Folder\LongName~Example.dat")]
    [InlineData(@"LongName~Example\Other~LongName\file.dat")]
    public void LongTildeComponentsAreAccepted(string relative)
    {
        using var fixture = new ConfinedFixture();
        var path = Path.Combine(fixture.Root, relative);
        var parent = Path.GetDirectoryName(path)!;
        var result = PathIndex.Build([parent], new Listing(p =>
            p == parent ? [new(path, false, null)] : []));
        Assert.Empty(result.Issues);
        Assert.Contains(result.Entries, e => e.Path == path && !e.IsDirectory);
    }

    [Theory]
    [InlineData(@"Folder\..\LongName~Example.dat")]
    [InlineData(@"Folder\\LongName~Example.dat")]
    [InlineData(@"Folder\LongName~Example.dat\")]
    public void NoncanonicalTildePathsAreRejected(string relative)
    {
        using var fixture = new ConfinedFixture();
        var root = Path.Combine(fixture.Root, "Folder");
        var path = Path.Combine(fixture.Root, relative);
        var result = PathIndex.Build([root], new Listing(_ => [new(path, false, null)]));
        Assert.Contains(result.Issues, i => i.Path == root && i.Reason == "ReadFailed");
        Assert.DoesNotContain(result.Entries, e => e.Path == path);
    }

    [Theory]
    [InlineData(@"Q:\Mount\..\Other")]
    [InlineData(@"Q:\Mount\Folder:stream")]
    [InlineData(@"Q:\Mount\.\Other")]
    [InlineData(@"Q:\Mount\Folder\\Other")]
    [InlineData(@"Q:\Mount\Folder/Other")]
    public void InvalidVolumeRelativePathsNeverReachTheListing(string path)
    {
        const string identity = @"\\?\Volume{12e43db3-b26a-4805-8ac3-ff9b72b91d10}\";
        var reads = 0;
        var source = new PathIndex.VerifiedVolumeSource(
            new([new(identity, [@"Q:\Mount"])], []),
            new Listing(_ => { reads++; return []; }), (_, _) => true);
        Assert.Throws<IOException>(() => source.ReadDirectory(path));
        Assert.Equal(0, reads);
    }

    [Fact]
    public void NestedGuidMountMapsLongTildeComponentsToTheSelectedVolume()
    {
        const string root = @"Q:\";
        const string mount = @"Q:\Mount~LongName";
        const string nested = @"Q:\Mount~LongName\Folder~LongName";
        const string identity = @"\\?\Volume{12e43db3-b26a-4805-8ac3-ff9b72b91d10}\";
        var observation = new VolumeEnumeration([new("parent", [root]), new(identity, [mount])], []);
        var physical = Path.Combine(identity, "Folder~LongName");
        var source = new PathIndex.VerifiedVolumeSource(observation, new Listing(path =>
        {
            Assert.Equal(physical, path);
            return [new(Path.Combine(path, "File~LongName.dat"), false, null)];
        }), (_, _) => true);
        var child = Assert.Single(source.ReadDirectory(nested));
        Assert.Equal(Path.Combine(nested, "File~LongName.dat"), child.Path);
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

using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorReconcileMetadataTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    private const string Root = @"Q:\";
    private const string FilePath = @"Q:\Example.exe";

    private sealed class Volumes(params VolumeObservation[] volumes) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(volumes, []);
    }

    private sealed class Listing(DateTimeOffset modified, long size) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => path == Root
            ? [new(FilePath, false, modified, SizeBytes: size)] : [];
    }

    private static PathIndexDocument WithMetadata(PathIndexDocument index) => index with
    {
        Entries = index.Entries.Select(e => e.Path == FilePath
            ? e with { Metadata = new(null, null, "PeEmpty") } : e).ToArray()
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MetadataSurvivesOnlyUnchangedFiles(bool allVolumes, bool changed)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var volumes = new Volumes(new VolumeObservation("first", [Root]));
        var source = new Listing(Time, 4);
        var initial = WithMetadata(allVolumes ? PathIndex.BuildAllVolumes(volumes, source, now: Time) :
            PathIndex.Build([Root], source, now: Time));
        PathIndex.WriteDatabase(db, initial, null);
        var next = new Listing(Time, changed ? 5 : 4);
        if (allVolumes)
            PathIndex.MonitorReconcileVolumes(db, volumes.Enumerate(Time), next, Time.AddMinutes(1),
                PathIndex.MonitorScope(initial), default);
        else
            PathIndex.MonitorReconcile(db, next, Time.AddMinutes(1), PathIndex.MonitorScope(initial), default);
        var saved = Assert.Single(PathIndex.Load(db).Entries, e => e.Path == FilePath);
        Assert.Equal(changed ? null : "PeEmpty", saved.Metadata?.Issue);
    }

    [Fact]
    public void ReusedMountDoesNotInheritMetadata()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var source = new Listing(Time, 4);
        var initial = WithMetadata(PathIndex.BuildAllVolumes(
            new Volumes(new VolumeObservation("first", [Root])), source, now: Time));
        PathIndex.WriteDatabase(db, initial, null);
        var observation = new VolumeEnumeration([
            new("first", [@"R:\"], false), new("replacement", [Root])
        ], []);
        var rebuilt = PathIndex.MonitorReconcileVolumes(db, observation, source, Time.AddMinutes(1),
            PathIndex.MonitorScope(initial), default);
        Assert.Null(Assert.Single(rebuilt.Entries, e => e.Path == FilePath).Metadata);
    }

    [Fact]
    public void CancellationBeforeLoadDoesNotOpenDatabase()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("missing.sqlite");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => PathIndex.MonitorReconcile(db,
            new Listing(Time, 4), Time, "", cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => PathIndex.MonitorReconcileVolumes(db,
            new([], []), new Listing(Time, 4), Time, "", cancellation.Token));
    }
}

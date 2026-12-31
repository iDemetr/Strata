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

    private const string LinkPath = @"Q:\Example.lnk";
    private sealed class AliasListing : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => path switch
        {
            @"Q:\" => [new(LinkPath, false, Time, SizeBytes: 4)],
            @"R:\" => [new(@"R:\Example.exe", false, Time, SizeBytes: 8)],
            @"T:\" => [new(@"T:\Example.exe", false, Time, SizeBytes: 8)],
            _ => []
        };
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ReassignedTargetAliasDoesNotReuseShortcutMetadata(bool reread, bool nested)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var source = new AliasListing();
        var mount = nested ? @"Q:\Mount" : @"U:\";
        var target = nested ? @"V:\Mount\Example.exe" : @"U:\Example.exe";
        var initial = PathIndex.BuildAllVolumes(new Volumes(
            new("q", [@"Q:\", @"V:\"]), new("r", [@"R:\", mount]), new("t", [@"T:\"])), source, now: Time);
        initial = initial with { Entries = initial.Entries.Select(e => e.Path == LinkPath
            ? e with { Metadata = new(null, target, null) } : e).ToArray() };
        PathIndex.WriteDatabase(db, initial, null);
        var next = new VolumeEnumeration([
            new("q", [@"Q:\", @"V:\"]), new("r", [@"R:\"]), new("t", [@"T:\", mount])
        ], []);
        var linkReads = 0;
        IndexMetadata ReadMetadata(PathIndexDocument _, IndexEntry entry)
        {
            if (entry.Path != LinkPath) return new(null, null, "PeEmpty");
            linkReads++;
            return new(null, @"U:\Updated.exe", null);
        }
        PathIndex.MonitorReconcileVolumes(db, next, source, Time.AddMinutes(1),
            PathIndex.MonitorScope(initial), default, readMetadata: reread ? ReadMetadata : null);
        var saved = Assert.Single(PathIndex.Load(db).Entries, e => e.Path == LinkPath);
        Assert.Equal(reread ? 1 : 0, linkReads);
        Assert.Equal(reread ? @"U:\Updated.exe" : null, saved.Metadata?.ShortcutTarget);
        if (!reread) Assert.Null(saved.Metadata);
    }

    [Fact]
    public void ConflictSurvivesUnrelatedTopologyChange()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var source = new AliasListing();
        var conflict = new ShortcutConflict(@"U:\Example.exe", @"V:\Example.exe");
        var initial = PathIndex.BuildAllVolumes(new Volumes(
            new("q", [@"Q:\"]), new("r", [@"R:\", @"U:\"]), new("t", [@"T:\", @"V:\"])), source, now: Time);
        initial = initial with { Entries = initial.Entries.Select(e => e.Path == LinkPath
            ? e with { Metadata = new(null, null, "ShortcutConflict") { Conflict = conflict } } : e).ToArray() };
        PathIndex.WriteDatabase(db, initial, null);
        var next = new VolumeEnumeration([
            new("q", [@"Q:\"], true), new("r", [@"R:\", @"U:\"], true),
            new("t", [@"T:\", @"V:\", @"W:\"], true)
        ], []);
        var rebuilt = PathIndex.MonitorReconcileVolumes(db, next, source, Time.AddMinutes(1),
            PathIndex.MonitorScope(initial), default);
        Assert.Equal(conflict, Assert.Single(rebuilt.Entries, e => e.Path == LinkPath).Metadata?.Conflict);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void RemappedConflictCandidateDoesNotReuseMetadata(bool remapLinkInfo, bool reread)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var source = new AliasListing();
        var conflict = new ShortcutConflict(@"U:\Example.exe", @"V:\Example.exe");
        var initial = PathIndex.BuildAllVolumes(new Volumes(
            new("q", [@"Q:\"]), new("r", [@"R:\", @"U:\"]), new("t", [@"T:\", @"V:\"])), source, now: Time);
        initial = initial with { Entries = initial.Entries.Select(e => e.Path == LinkPath
            ? e with { Metadata = new(null, null, "ShortcutConflict") { Conflict = conflict } } : e).ToArray() };
        PathIndex.WriteDatabase(db, initial, null);
        var next = new VolumeEnumeration([
            new("q", [@"Q:\"], true),
            new("r", remapLinkInfo ? [@"R:\"] : [@"R:\", @"U:\", @"V:\"], true),
            new("t", remapLinkInfo ? [@"T:\", @"U:\", @"V:\"] : [@"T:\"], true)
        ], []);
        var linkReads = 0;
        IndexMetadata Read(PathIndexDocument _, IndexEntry entry)
        {
            if (entry.Path != LinkPath) return new(null, null, "PeEmpty");
            linkReads++;
            return new(null, @"T:\Updated.exe", null);
        }
        PathIndex.MonitorReconcileVolumes(db, next, source, Time.AddMinutes(1),
            PathIndex.MonitorScope(initial), default, readMetadata: reread ? Read : null);
        var saved = Assert.Single(PathIndex.Load(db).Entries, e => e.Path == LinkPath);
        Assert.Equal(reread ? 1 : 0, linkReads);
        Assert.Null(saved.Metadata?.Conflict);
        if (reread) Assert.Equal(@"T:\Updated.exe", saved.Metadata?.ShortcutTarget);
        else Assert.Null(saved.Metadata);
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

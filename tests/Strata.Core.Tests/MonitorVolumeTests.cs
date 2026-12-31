using CORE.Indexing;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorVolumeTests
{
    private sealed class ModelVolumes : IVolumeMonitorSource
    {
        public VolumeObservation[] Volumes = [new("first", [@"Q:\"])];
        public string[] Failures = [];
        public int ListingCount;
        public string? Unwatched;
        public string? FailAfterBind;
        public Action<MonitorHint>? Notify;
        public PathIndexDocument? Bound;
        public readonly Dictionary<string, IndexNode[]> Listings = new(StringComparer.OrdinalIgnoreCase);
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(Volumes, Failures);
        public IPathIndexSource VerifiedSource(VolumeEnumeration observation) => new Verified(this, observation);
        private sealed class Verified(ModelVolumes model, VolumeEnumeration observation) : IPathIndexSource
        {
            public IReadOnlyList<IndexNode> ReadDirectory(string path)
            {
                model.ListingCount++;
                if (!observation.Volumes.Any(v => v.Available && v.Mounts.Contains(path, StringComparer.OrdinalIgnoreCase)))
                    throw new DriveNotFoundException();
                return model.Listings.TryGetValue(path, out var nodes) ? nodes : [];
            }
        }
        public void Bind(PathIndexDocument header)
        {
            Bound = header;
            if (FailAfterBind == null) return;
            Unwatched = FailAfterBind;
            FailAfterBind = null;
        }
        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify)
        {
            Notify = notify;
            return roots.Select(r => new MonitorNotice(r, r == Unwatched ? "Unavailable" : "Watching")).ToArray();
        }
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            ListingCount++;
            if (Bound?.Topology is { } topology)
            {
                var old = topology.Volumes.FirstOrDefault(v => StringComparer.OrdinalIgnoreCase.Equals(v.Root, path));
                if (old == null || !Volumes.Any(v => v.Available && v.Identity == old.Identity &&
                    v.Mounts.Contains(path, StringComparer.OrdinalIgnoreCase))) throw new DriveNotFoundException();
            }
            return Listings.TryGetValue(path, out var nodes) ? nodes : [];
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwappedDriveLettersRecheckWindowBetweenListingAndSubscription(bool offlineFirst)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("swap.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes
        {
            Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"]), new("stable", [@"S:\"])]
        };
        source.Listings[@"S:\"] = [new(@"S:\Editor.exe", false, now, SizeBytes: 4)];
        var initial = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(initial);
        PathIndex.WriteDatabase(db, initial, null);
        var reads = new List<string>();
        using var monitor = new IndexMonitor(db, source, (_, entry) =>
        {
            reads.Add(entry.Path);
            return new(null, null, "PeEmpty");
        });
        monitor.Tick(now.AddSeconds(1));
        if (offlineFirst)
        {
            source.Volumes = [new("stable", [@"S:\"])];
            monitor.Tick(now.AddMilliseconds(1500));
            Assert.True(PathIndex.Load(db).Entries.Single(e => e.Path == @"Q:\").Stale);
        }
        source.Volumes = [new("first", [@"R:\"]), new("second", [@"Q:\"]), new("stable", [@"S:\"])];
        source.Listings[@"Q:\"] = [new(@"Q:\Changed.exe", false, now, SizeBytes: 4)];
        monitor.Tick(now.AddSeconds(2));
        Assert.Equal(2, PathIndex.Load(db).MonitorGaps!.Count(g => g.Reason == "SourceRebound"));
        reads.Clear();
        // No hint for changes made during watcher replacement.
        source.Listings[@"R:\"] = [new(@"R:\Missed.dat", false, now, SizeBytes: 8)];
        monitor.Tick(now.AddSeconds(3));
        var saved = PathIndex.Load(db);
        Assert.Contains(saved.Entries, e => e.Path == @"R:\Missed.dat" && !e.Stale);
        Assert.Equal(@"Q:\Changed.exe", Assert.Single(reads));
        var gaps = saved.MonitorGaps!.Where(g => g.Reason == "SourceRebound").OrderBy(g => g.Root).ToArray();
        Assert.Equal(new[] { @"Q:\", @"R:\" }, gaps.Select(g => g.Root));
        Assert.All(gaps, gap =>
        {
            Assert.Equal(now.AddMilliseconds(offlineFirst ? 1500 : 1000), gap.FromUtc);
            Assert.Equal(now.AddSeconds(3), gap.UntilUtc);
        });
        source.ListingCount = 0;
        monitor.Tick(now.AddSeconds(4));
        Assert.Equal(0, source.ListingCount);
    }

    [Fact]
    public void ReadableUnwatchedVolumeDoesNotReuseMetadataOrInvalidateOtherVolumes()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("unwatched.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-10);
        const string first = @"Q:\Editor.lnk";
        const string second = @"R:\Editor.lnk";
        var source = new ModelVolumes { Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"])] };
        source.Listings[@"Q:\"] = [new(first, false, now, SizeBytes: 4)];
        source.Listings[@"R:\"] = [new(second, false, now, SizeBytes: 4)];
        var initial = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(initial);
        PathIndex.WriteDatabase(db, initial, null);
        var reads = new List<string>();
        var target = @"Q:\Original.exe";
        using var monitor = new IndexMonitor(db, source, (_, entry) =>
        {
            reads.Add(entry.Path);
            return new(null, target, null);
        });
        monitor.Tick(now.AddSeconds(1));
        reads.Clear();
        source.FailAfterBind = @"Q:\";
        var failure = now.AddMinutes(6);
        var notices = monitor.Tick(failure);
        Assert.Contains(notices, n => n.Root == @"Q:\" && n.Status == "Unavailable");
        Assert.Contains(PathIndex.Load(db).MonitorGaps!, g => g.Root == @"Q:\" &&
            g.Reason == "SourceUnavailable" && g.UntilUtc == failure);
        target = @"Q:\Changed.exe";
        source.Unwatched = null;
        monitor.Tick(failure.AddSeconds(1));
        Assert.Equal(first, Assert.Single(reads));
        var saved = PathIndex.Load(db);
        Assert.Equal(target, saved.Entries.Single(e => e.Path == first).Metadata?.ShortcutTarget);
        Assert.Equal(@"Q:\Original.exe", saved.Entries.Single(e => e.Path == second).Metadata?.ShortcutTarget);
        Assert.DoesNotContain(saved.MonitorGaps!, g => g.Root == @"R:\" && g.Reason == "SourceUnavailable");
    }

    [Fact]
    public void ReusedMoveSourceRecordsEveryAffectedRootAndSkipsUnrelatedVolumes()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("moves.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes
        {
            Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"]), new("third", [@"S:\"])]
        };
        const string old = @"Q:\old.dat";
        const string moved = @"R:\new.dat";
        source.Listings[@"Q:\"] = [new(old, false, now, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(db, index, null);
        using var monitor = new IndexMonitor(db, source);
        monitor.Tick(now.AddSeconds(1));
        source.Listings[@"R:\"] = [new(moved, false, now, SizeBytes: 4)];
        source.Notify!(new(old, IndexChangeKind.Move, moved));
        source.Notify!(new(old, IndexChangeKind.Create));
        monitor.Tick(now.AddSeconds(2));
        var saved = PathIndex.Load(db);
        Assert.Contains(saved.Entries, e => e.Path == moved);
        Assert.Contains(saved.Entries, e => e.Path == old);
        Assert.Equal(new[] { @"Q:\", @"R:\" }, saved.MonitorGaps!
            .Where(g => g.Reason == "ReconciledWithoutEvents").Select(g => g.Root).Order());
    }

    [Fact]
    public void IdleCheckpointPreservesAliasShortcutEvidenceAfterReload()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("alias.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        const string exe = @"Q:\App.exe";
        const string link = @"Q:\Start.lnk";
        const string target = @"R:\App.exe";
        var source = new ModelVolumes { Volumes = [new("first", [@"Q:\", @"R:\"])] };
        source.Listings[@"Q:\"] = [new(exe, false, now, SizeBytes: 4), new(link, false, now, SizeBytes: 8)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source, (_, entry) =>
            entry.Path == link ? new(null, target, null) : new(null, null, "PeEmpty"));

        // The first tick reconciles the initial monitor session and collects fictional metadata.
        monitor.Tick(now.AddSeconds(1));
        var baseline = PathIndex.Load(database);
        Assert.Equal("IndexedPathMatch", Assert.Single(IndexedRecognition.Evidence(baseline, link), e => e.Path == link).Status);
        source.ListingCount = 0;

        monitor.Tick(now.AddSeconds(2));
        var reloaded = PathIndex.Load(database);
        Assert.True(reloaded.Topology!.EnumeratedUtc > baseline.Topology!.EnumeratedUtc);
        Assert.Equal(0, source.ListingCount);
        Assert.Equal("IndexedPathMatch", Assert.Single(IndexedRecognition.Evidence(reloaded, link), e => e.Path == link).Status);
    }

    [Fact]
    public void EnumerationFailuresAndRecoveryArePersistedWithoutRelisting()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("volumes.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes();
        source.Listings[@"Q:\"] = [new(@"Q:\old.dat", false, now, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        var baseline = PathIndex.Load(database);
        source.ListingCount = 0;

        source.Failures = ["EnumerationUnavailable"];
        monitor.Tick(now.AddSeconds(2));
        var failed = PathIndex.Load(database);
        Assert.Equal(source.Failures, failed.Topology!.Failures);
        Assert.Equal(baseline.Entries, failed.Entries);
        Assert.Equal(0, source.ListingCount);

        source.Failures = [];
        monitor.Tick(now.AddSeconds(3));
        var recovered = PathIndex.Load(database);
        Assert.Empty(recovered.Topology!.Failures);
        Assert.Equal(baseline.Entries, recovered.Entries);
        Assert.Equal(0, source.ListingCount);
    }

    [Fact]
    public void ChangedUnavailableReasonIsPersistedWithoutRelisting()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("volumes.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes();
        source.Listings[@"Q:\"] = [new(@"Q:\old.dat", false, now, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Volumes = [new("first", [@"Q:\"], false, "Offline")];
        monitor.Tick(now.AddSeconds(2));
        var offline = PathIndex.Load(database);
        Assert.True(offline.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.Equal("Offline", offline.Topology!.Volumes.Single().Reason);
        source.ListingCount = 0;

        source.Volumes = [new("first", [@"Q:\"], false, "AccessDenied")];
        monitor.Tick(now.AddSeconds(3));
        var changed = PathIndex.Load(database);
        Assert.Equal("AccessDenied", changed.Topology!.Volumes.Single().Reason);
        Assert.Equal(offline.Entries, changed.Entries);
        Assert.Equal(0, source.ListingCount);
    }

    [Fact]
    public void AllVolumesAddsNewMountWithoutTransferringReusedDriveHistory()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("volumes.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes();
        source.Listings[@"Q:\"] = [new(@"Q:\old.dat", false, now, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        Assert.Empty(source.Bound!.Entries);
        Assert.Contains(PathIndex.Load(database).Entries, e => e.Path == @"Q:\old.dat");
        source.Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"])];
        source.Listings[@"R:\"] = [new(@"R:\new.dat", false, now, SizeBytes: 8)];
        monitor.Tick(now.AddSeconds(2));
        Assert.Contains(PathIndex.Load(database).Entries, e => e.Path == @"R:\new.dat");
        source.Volumes = [new("replacement", [@"Q:\"]), new("second", [@"R:\"])];
        source.Listings[@"Q:\"] = [new(@"Q:\replacement.dat", false, now, SizeBytes: 4)];
        monitor.Tick(now.AddSeconds(3));
        var preserved = PathIndex.Load(database);
        Assert.True(preserved.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.DoesNotContain(preserved.Entries, e => e.Path == @"Q:\replacement.dat");
        Assert.Contains(preserved.MonitorGaps!, g => g.Reason == "TopologyUnresolved");

        source.ListingCount = 0;
        source.Failures = ["EnumerationUnavailable"];
        monitor.Tick(now.AddSeconds(4));
        var unresolved = PathIndex.Load(database);
        Assert.Equal("first", unresolved.Topology!.Volumes.Single(v => v.Root == @"Q:\").Identity);
        Assert.True(unresolved.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.DoesNotContain(unresolved.Entries, e => e.Path == @"Q:\replacement.dat");
        Assert.DoesNotContain(unresolved.MonitorGaps!, g => g.Reason == "EventOverflow");
        Assert.Equal(0, source.ListingCount);

        source.Listings[@"R:\"] = [new(@"R:\new.dat", false, now, SizeBytes: 8),
            new(@"R:\created.dat", false, now, SizeBytes: 16)];
        source.Notify!(new(@"R:\created.dat", IndexChangeKind.Create));
        monitor.Tick(now.AddSeconds(5));
        var updated = PathIndex.Load(database);
        Assert.Contains(updated.Entries, e => e.Path == @"R:\created.dat" && !e.Stale);
        Assert.True(updated.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.DoesNotContain(updated.Entries, e => e.Path == @"Q:\replacement.dat");

        source.Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"])];
        source.Failures = [];
        source.Listings[@"Q:\"] = [new(@"Q:\old.dat", false, now, SizeBytes: 4),
            new(@"Q:\recovered.dat", false, now, SizeBytes: 12)];
        monitor.Tick(now.AddSeconds(6));
        var recovered = PathIndex.Load(database);
        Assert.Equal("first", recovered.Topology!.Volumes.Single(v => v.Root == @"Q:\").Identity);
        Assert.False(recovered.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.Contains(recovered.Entries, e => e.Path == @"Q:\recovered.dat" && !e.Stale);
        Assert.DoesNotContain(recovered.Entries, e => e.Path == @"Q:\replacement.dat");
        Assert.True(source.ListingCount > 0);
    }
}

using CORE.Indexing;
using CORE.Plugins.Library;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorMetadataRefreshTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UtcNow.AddMinutes(-20);

    private sealed class Source(string root) : IMonitorSource
    {
        public readonly List<IndexNode> Nodes = [];
        public Action<MonitorHint>? Notify;
        public bool Offline;
        public bool NotificationsUnavailable;
        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify)
        {
            Notify = notify;
            return [new(root, Offline || NotificationsUnavailable ? "Unavailable" : "Watching")];
        }
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (Offline) throw new DriveNotFoundException();
            if (path != root) throw new DirectoryNotFoundException();
            return Nodes.ToArray();
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadableRootWithoutNotificationsRefreshesMetadataOnReconciliationOnly(bool metadataEnabled)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("unavailable-notifications.sqlite");
        var root = fixture.PathFor("fictional");
        var link = Path.Combine(root, "app.lnk");
        var source = new Source(root);
        source.Nodes.Add(new(link, false, Time, SizeBytes: 4));
        var initial = PathIndex.Build([root], source, now: Time);
        const string previous = @"Q:\Apps\previous.exe";
        PathIndex.WriteDatabase(db, initial with
        {
            Entries = initial.Entries.Select(e => e.Path == link
                ? e with { Metadata = new(null, previous, null) } : e).ToArray()
        }, null);
        var reads = 0;
        var target = @"Q:\Apps\first.exe";
        IndexMetadata Read(PathIndexDocument _, IndexEntry entry)
        {
            Assert.Equal(link, entry.Path);
            reads++;
            return new(null, target, null);
        }
        using var monitor = new IndexMonitor(db, source, metadataEnabled ? Read : null);
        monitor.Tick(Time.AddSeconds(1));
        Assert.Equal(metadataEnabled ? 1 : 0, reads);
        Assert.Equal(metadataEnabled ? target : previous,
            PathIndex.Load(db).Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);

        // The listing stays readable and the shortcut's statistics stay unchanged.
        source.NotificationsUnavailable = true;
        target = @"Q:\Apps\second.exe";
        monitor.Tick(Time.AddSeconds(2));
        Assert.Equal(metadataEnabled ? 2 : 0, reads);
        var saved = PathIndex.Load(db);
        Assert.Equal(metadataEnabled ? target : null, saved.Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);
        Assert.Contains(saved.MonitorGaps!, g => g.Root == root && g.Reason == "SourceUnavailable");

        target = @"Q:\Apps\third.exe";
        monitor.Tick(Time.AddSeconds(3));
        Assert.Equal(metadataEnabled ? 2 : 0, reads);
        Assert.Equal(metadataEnabled ? @"Q:\Apps\second.exe" : null,
            PathIndex.Load(db).Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);

        monitor.Tick(Time.AddMinutes(6));
        Assert.Equal(metadataEnabled ? 3 : 0, reads);
        saved = PathIndex.Load(db);
        Assert.Equal(metadataEnabled ? target : null, saved.Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);
        var gap = Assert.Single(saved.MonitorGaps!, g => g.Root == root && g.Reason == "SourceUnavailable");
        Assert.Equal(Time.AddSeconds(1), gap.FromUtc);
        Assert.Equal(Time.AddMinutes(6), gap.UntilUtc);
    }

    private sealed class Volumes : IVolumeMonitorSource
    {
        public Action<MonitorHint>? Notify;
        public readonly Dictionary<string, IndexNode[]> Listings = new(StringComparer.OrdinalIgnoreCase);
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new([new("fictional", [@"Q:\"])], []);
        public IPathIndexSource VerifiedSource(VolumeEnumeration observation) => this;
        public void Bind(PathIndexDocument header) { }
        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify)
        {
            Notify = notify;
            return roots.Select(r => new MonitorNotice(r, "Watching")).ToArray();
        }
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => Listings.TryGetValue(path, out var nodes) ? nodes : [];
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EventLossWithoutMetadataReaderDropsUnverifiedCardEvidence(bool allVolumes, bool overflow)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("lost.sqlite");
        const string root = @"Q:\";
        const string exe = @"Q:\Editor.exe";
        const string link = @"Q:\Editor.lnk";
        const string other = @"Q:\Other.exe";
        var source = new Volumes();
        source.Listings[root] = [new(exe, false, Time, SizeBytes: 4), new(link, false, Time, SizeBytes: 4),
            new(other, false, Time, SizeBytes: 4)];
        var index = allVolumes ? PathIndex.BuildAllVolumes(source, source, now: Time)
            : PathIndex.Build([root], source, now: Time);
        PathIndex.WriteDatabase(db, index with
        {
            Entries = index.Entries.Select(e => e.Path == exe ? e with { Metadata = new(null, null, "PeEmpty") }
                : e.Path == link ? e with { Metadata = new(null, exe, null) } : e).ToArray()
        }, null);
        using var monitor = new IndexMonitor(db, source);
        monitor.Tick(Time.AddSeconds(1));
        string[] Evidence() => IndexedCards.Build(PathIndex.Load(db)).Cards.SelectMany(c => c.Instances)
            .SelectMany(i => i.Executables).Single(e => e.Path == exe).Evidence.ToArray();
        Assert.Contains("Shortcut references this path: " + link, Evidence());
        source.Notify!(new(null, overflow ? IndexChangeKind.Offline : IndexChangeKind.Modify));
        monitor.Tick(Time.AddSeconds(2));
        var saved = PathIndex.Load(db);
        Assert.Contains(saved.MonitorGaps!, g => g.Reason == (overflow ? "EventOverflow" : "ReconciledWithoutEvents"));
        foreach (var path in new[] { exe, link })
        {
            var entry = saved.Entries.Single(e => e.Path == path);
            Assert.False(entry.Stale);
            Assert.Null(entry.Metadata);
            Assert.Equal(MetadataAbsence.Invalidated, entry.MissingMetadata);
        }
        Assert.Equal(MetadataAbsence.NotRequested, saved.Entries.Single(e => e.Path == other).MissingMetadata);
        Assert.DoesNotContain("Shortcut references this path: " + link, Evidence());
    }

    [Fact]
    public void VolumeStartupRefreshesOnlyEligibleEntries()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("volumes.sqlite");
        var source = new Volumes();
        source.Listings[@"Q:\"] = [new(@"Q:\app.exe", false, Time, SizeBytes: 4),
            new(@"Q:\app.lnk", false, Time, SizeBytes: 4), new(@"Q:\notes.txt", false, Time, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source, now: Time);
        PathIndex.WriteDatabase(db, index, null);
        var reads = new List<string>();
        using var monitor = new IndexMonitor(db, source, (_, entry) =>
        {
            reads.Add(entry.Path);
            return entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? new(null, null, "PeEmpty") : new(null, @"Q:\app.exe", null);
        });
        monitor.Tick(Time.AddSeconds(1));
        Assert.Equal(2, reads.Count);
        Assert.Contains(@"Q:\app.exe", reads);
        Assert.Contains(@"Q:\app.lnk", reads);
        Assert.DoesNotContain(@"Q:\notes.txt", reads);
    }

    [Fact]
    public void StartupHintsMoveAndOverflowRefreshEvidenceWithoutReadingOtherFiles()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("monitor.sqlite");
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "app.exe");
        var link = Path.Combine(root, "app.lnk");
        var moved = Path.Combine(root, "moved.lnk");
        var other = Path.Combine(root, "notes.txt");
        var source = new Source(root);
        source.Nodes.AddRange([new(exe, false, Time, SizeBytes: 4), new(link, false, Time, SizeBytes: 4),
            new(other, false, Time, SizeBytes: 4)]);
        var index = PathIndex.Build([root], source, now: Time);
        index = index with { Entries = index.Entries.Select(e => e.Path == exe
            ? e with { Metadata = new(null, null, "PeEmpty") } : e).ToArray() };
        index = PathIndex.ConfigureJournal(index, [root], TimeSpan.FromDays(1), Time);
        PathIndex.WriteDatabase(db, index, null);
        var reads = new List<string>();
        var generation = 0;
        IndexMetadata Read(PathIndexDocument _, IndexEntry entry)
        {
            reads.Add(entry.Path);
            return entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? new(null, null, generation == 0 ? "PeEmpty" : "PeUnavailable")
                : new(null, generation == 0 ? @"Q:\Apps\first.exe" : @"Q:\Apps\second.exe", null);
        }
        using var monitor = new IndexMonitor(db, source, Read);
        monitor.Tick(Time.AddSeconds(1));
        Assert.Equal(2, reads.Count);
        Assert.DoesNotContain(other, reads);
        reads.Clear();
        generation++;
        source.Notify!(new(exe, IndexChangeKind.Modify));
        source.Notify!(new(link, IndexChangeKind.Modify));
        monitor.Tick(Time.AddSeconds(2));
        Assert.Equal(2, reads.Count);
        var saved = PathIndex.Load(db);
        Assert.Equal("PeUnavailable", saved.Entries.Single(e => e.Path == exe).Metadata?.Issue);
        Assert.Equal(@"Q:\Apps\second.exe", saved.Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);
        Assert.Empty(PathIndex.ReadJournal(saved, Time.AddSeconds(2)));
        source.Nodes[0] = new(exe, false, Time.AddSeconds(1), SizeBytes: 5);
        source.Notify!(new(exe, IndexChangeKind.Modify));
        monitor.Tick(Time.AddSeconds(3));
        Assert.Single(PathIndex.ReadJournal(PathIndex.Load(db), Time.AddSeconds(3)));
        reads.Clear();
        source.Nodes[1] = new(moved, false, Time, SizeBytes: 4);
        source.Notify!(new(link, IndexChangeKind.Move, moved));
        monitor.Tick(Time.AddSeconds(4));
        Assert.Contains(moved, reads);
        Assert.NotNull(saved.Entries.Single(e => e.Path == link).Metadata);
        Assert.NotNull(PathIndex.Load(db).Entries.Single(e => e.Path == moved).Metadata);
        reads.Clear();
        source.Notify!(new(null, IndexChangeKind.Offline));
        monitor.Tick(Time.AddSeconds(5));
        Assert.Equal(2, reads.Count);
        Assert.DoesNotContain(other, reads);
        reads.Clear();
        source.Offline = true;
        monitor.Tick(Time.AddSeconds(6));
        Assert.Empty(reads);
        Assert.True(PathIndex.Load(db).Entries.Single(e => e.Path == exe).Stale);
        source.Offline = false;
        monitor.Tick(Time.AddSeconds(7));
        Assert.Equal(2, reads.Count);
    }

    [Fact]
    public void MoveAndRecreationWithSameStatsRefreshBothShortcutTargets()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("recreated-link.sqlite");
        var root = fixture.PathFor("fictional");
        var link = Path.Combine(root, "app.lnk");
        var moved = Path.Combine(root, "moved.lnk");
        var first = Path.Combine(root, "first.exe");
        var second = Path.Combine(root, "second.exe");
        var source = new Source(root);
        source.Nodes.Add(new(first, false, Time, SizeBytes: 16));
        source.Nodes.Add(new(second, false, Time, SizeBytes: 16));
        source.Nodes.Add(new(link, false, Time, SizeBytes: 4));
        PathIndex.WriteDatabase(db, PathIndex.Build([root], source, now: Time), null);
        var recreated = false;
        var reads = new List<string>();
        using var monitor = new IndexMonitor(db, source, (_, entry) =>
        {
            if (entry.Path == first || entry.Path == second) return new(null, null, "PeEmpty");
            reads.Add(entry.Path);
            return new(null, recreated && entry.Path == link ? second : first, null);
        });
        monitor.Tick(Time.AddSeconds(1));
        Assert.Equal(first, PathIndex.Load(db).Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);

        // The moved shortcut and its replacement have identical file statistics.
        recreated = true;
        reads.Clear();
        source.Nodes.Add(new(moved, false, Time, SizeBytes: 4));
        source.Notify!(new(link, IndexChangeKind.Move, moved));
        source.Notify!(new(link, IndexChangeKind.Create));
        monitor.Tick(Time.AddSeconds(2));

        Assert.Contains(link, reads);
        Assert.Contains(moved, reads);
        var saved = PathIndex.Load(db);
        Assert.Equal(second, saved.Entries.Single(e => e.Path == link).Metadata?.ShortcutTarget);
        Assert.Equal(first, saved.Entries.Single(e => e.Path == moved).Metadata?.ShortcutTarget);
        var executables = IndexedCards.Build(saved).Cards.SelectMany(c => c.Instances)
            .SelectMany(i => i.Executables).ToArray();
        var original = Assert.Single(executables, e => e.Path == first);
        var replacement = Assert.Single(executables, e => e.Path == second);
        Assert.Contains("Shortcut references this path: " + moved, original.Evidence);
        Assert.DoesNotContain("Shortcut references this path: " + link, original.Evidence);
        Assert.Contains("Shortcut references this path: " + link, replacement.Evidence);
        Assert.DoesNotContain("Shortcut references this path: " + moved, replacement.Evidence);
    }

    [Fact]
    public void PeriodicReconciliationRetriesTransientMetadataWithoutRereadingSuccess()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("retry.sqlite");
        var root = fixture.PathFor("fictional");
        var changed = Path.Combine(root, "changed.exe");
        var unavailable = Path.Combine(root, "unavailable.exe");
        var shortcut = Path.Combine(root, "unavailable.lnk");
        var good = Path.Combine(root, "good.lnk");
        var source = new Source(root);
        source.Nodes.AddRange([new(changed, false, Time, SizeBytes: 4), new(unavailable, false, Time, SizeBytes: 4),
            new(shortcut, false, Time, SizeBytes: 4), new(good, false, Time, SizeBytes: 4)]);
        PathIndex.WriteDatabase(db, PathIndex.Build([root], source, now: Time), null);
        var reads = new List<string>();
        var recovered = false;
        using var monitor = new IndexMonitor(db, source, (_, entry) =>
        {
            reads.Add(entry.Path);
            if (entry.Path == good) return new(null, @"Q:\Apps\good.exe", null);
            if (!recovered)
                return new(null, null, entry.Path == changed ? "ChangedDuringRead" :
                    entry.Path == unavailable ? "PeUnavailable" : "ShortcutUnavailable");
            return entry.Path == shortcut ? new(null, @"Q:\Apps\recovered.exe", null) : new(null, null, "PeEmpty");
        });
        monitor.Tick(Time.AddSeconds(1));
        Assert.Equal(4, reads.Count);
        reads.Clear();
        recovered = true;
        monitor.Tick(Time.AddMinutes(6));
        Assert.Equal(3, reads.Count);
        Assert.Contains(changed, reads);
        Assert.Contains(unavailable, reads);
        Assert.Contains(shortcut, reads);
        Assert.DoesNotContain(good, reads);
        var saved = PathIndex.Load(db);
        Assert.Equal("PeEmpty", saved.Entries.Single(e => e.Path == changed).Metadata?.Issue);
        Assert.Equal("PeEmpty", saved.Entries.Single(e => e.Path == unavailable).Metadata?.Issue);
        Assert.Equal(@"Q:\Apps\recovered.exe", saved.Entries.Single(e => e.Path == shortcut).Metadata?.ShortcutTarget);
        Assert.Equal(@"Q:\Apps\good.exe", saved.Entries.Single(e => e.Path == good).Metadata?.ShortcutTarget);
    }

    [Fact]
    public void CancelledIncrementalReadKeepsStatMetadataAndJournalAtomic()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("incremental-cancel.sqlite");
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "app.exe");
        var source = new Source(root);
        source.Nodes.Add(new(exe, false, Time, SizeBytes: 4));
        var index = PathIndex.ConfigureJournal(PathIndex.Build([root], source, now: Time), [root], TimeSpan.FromDays(1), Time);
        PathIndex.WriteDatabase(db, index, null);
        using var cancellation = new CancellationTokenSource();
        var cancel = false;
        var updated = false;
        using var monitor = new IndexMonitor(db, source, (_, _) =>
        {
            if (cancel) cancellation.Cancel();
            return new(null, null, updated ? "PeUnavailable" : "PeEmpty");
        });
        monitor.Tick(Time.AddSeconds(1));
        updated = true;
        source.Nodes[0] = new(exe, false, Time.AddSeconds(2), SizeBytes: 5);
        source.Notify!(new(exe, IndexChangeKind.Modify));
        cancel = true;
        Assert.Throws<OperationCanceledException>(() => monitor.Tick(Time.AddSeconds(3), cancellation.Token));
        var saved = PathIndex.Load(db);
        var old = saved.Entries.Single(e => e.Path == exe);
        Assert.Equal(Time, old.LastWriteUtc);
        Assert.Equal(4L, old.SizeBytes);
        Assert.Equal("PeEmpty", old.Metadata?.Issue);
        Assert.Empty(PathIndex.ReadJournal(saved, Time.AddSeconds(3)));
        cancel = false;
        monitor.Tick(Time.AddSeconds(4));
        var afterRetry = PathIndex.Load(db);
        var retried = afterRetry.Entries.Single(e => e.Path == exe);
        Assert.Equal(Time.AddSeconds(2), retried.LastWriteUtc);
        Assert.Equal(5L, retried.SizeBytes);
        Assert.Equal("PeUnavailable", retried.Metadata?.Issue);
        // The lost hint is recovered by reconciliation, which does not invent journal events.
        Assert.Empty(PathIndex.ReadJournal(afterRetry, Time.AddSeconds(4)));
    }

    [Fact]
    public void CancellationDuringMetadataReadDoesNotCommitAndRetryRefreshes()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("cancel.sqlite");
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "app.exe");
        var source = new Source(root);
        source.Nodes.Add(new(exe, false, Time, SizeBytes: 4));
        PathIndex.WriteDatabase(db, PathIndex.Build([root], source, now: Time), null);
        using var cancellation = new CancellationTokenSource();
        var cancel = true;
        using var monitor = new IndexMonitor(db, source, (_, _) =>
        {
            if (cancel) cancellation.Cancel();
            return new(null, null, "PeEmpty");
        });
        Assert.Throws<OperationCanceledException>(() => monitor.Tick(Time.AddSeconds(1), cancellation.Token));
        var saved = PathIndex.Load(db);
        Assert.Null(saved.Entries.Single(e => e.Path == exe).Metadata);
        Assert.Null(saved.MonitorCheckpointUtc);
        cancel = false;
        monitor.Tick(Time.AddSeconds(2));
        Assert.Equal("PeEmpty", PathIndex.Load(db).Entries.Single(e => e.Path == exe).Metadata?.Issue);
    }

    [Fact]
    public void DisabledMonitoringDoesNotAddMetadata()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("disabled.sqlite");
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "app.exe");
        var source = new Source(root);
        source.Nodes.Add(new(exe, false, Time, SizeBytes: 4));
        PathIndex.WriteDatabase(db, PathIndex.Build([root], source, now: Time), null);
        using var monitor = new IndexMonitor(db, source);
        monitor.Tick(Time.AddSeconds(1));
        source.Notify!(new(exe, IndexChangeKind.Modify));
        monitor.Tick(Time.AddSeconds(2));
        Assert.Null(PathIndex.Load(db).Entries.Single(e => e.Path == exe).Metadata);
    }
}

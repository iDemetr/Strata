using CORE.Indexing;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexMonitorTests
{
    private sealed class ModelSource(string root) : IMonitorSource
    {
        public bool Offline { get; set; }
        public bool Disposed { get; private set; }
        public int Reads { get; private set; }
        public Action? OnRead { get; set; }
        public List<IndexNode> Nodes { get; } = [];
        private Action<MonitorHint>? notify;

        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> callback)
        {
            notify = callback;
            return [new(root, Offline ? "Unavailable" : "Watching")];
        }

        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            Reads++;
            OnRead?.Invoke();
            if (Offline) throw new DriveNotFoundException();
            if (!StringComparer.OrdinalIgnoreCase.Equals(path, root)) throw new DirectoryNotFoundException();
            return Nodes.ToArray();
        }

        public void Send(string? path, IndexChangeKind kind) => notify!(new(path, kind));
        public void SendMove(string path, string destination) => notify!(new(path, IndexChangeKind.Move, destination));
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void CancellationBeforeAndDuringReconciliationDoesNotCommit()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("cancel.sqlite");
        var root = fixture.PathFor("fictional");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        source.Nodes.Add(new(Path.Combine(root, "old.dat"), false, now, SizeBytes: 1));
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);
        using var monitor = new IndexMonitor(database, source);
        using var before = new CancellationTokenSource();
        before.Cancel();
        Assert.Throws<OperationCanceledException>(() => monitor.Tick(now.AddSeconds(1), before.Token));
        using var during = new CancellationTokenSource();
        source.Nodes.Clear();
        source.OnRead = during.Cancel;
        Assert.Throws<OperationCanceledException>(() => monitor.Tick(now.AddSeconds(2), during.Token));
        var saved = PathIndex.Load(database);
        Assert.Contains(saved.Entries, e => e.Path.EndsWith("old.dat", StringComparison.Ordinal));
        Assert.Null(saved.MonitorCheckpointUtc);
        source.OnRead = null;
        monitor.Tick(now.AddSeconds(3));
        Assert.DoesNotContain(PathIndex.Load(database).Entries, e => e.Path.EndsWith("old.dat", StringComparison.Ordinal));
    }

    [Fact]
    public void MoveFollowedByRecreatedSourceReconcilesWithoutInventingEvents()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("recreated.sqlite");
        var root = fixture.PathFor("fictional");
        var old = Path.Combine(root, "old.dat");
        var target = Path.Combine(root, "new.dat");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        source.Nodes.Add(new(old, false, now, SizeBytes: 4));
        var index = PathIndex.ConfigureJournal(PathIndex.Build([root], source, now: now), [root], TimeSpan.FromDays(1), now);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes[0] = new(target, false, now, SizeBytes: 4);
        source.Nodes.Add(new(old, false, now, SizeBytes: 4));
        source.SendMove(old, target);
        source.Send(old, IndexChangeKind.Create);
        monitor.Tick(now.AddSeconds(2));
        var saved = PathIndex.Load(database);
        Assert.Contains(saved.Entries, e => e.Path == old);
        Assert.Contains(saved.Entries, e => e.Path == target);
        Assert.Empty(PathIndex.ReadJournal(saved, now.AddSeconds(2)));
        Assert.Contains(saved.MonitorGaps!, g => g.Root == root && g.Reason == "ReconciledWithoutEvents" &&
            g.FromUtc == now.AddSeconds(1) && g.UntilUtc == now.AddSeconds(2));
    }

    [Fact]
    public void IncomingMoveWithoutAnIndexedSourceRefreshesOnlyTheSavedScope()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("incoming.sqlite");
        var root = fixture.PathFor("fictional");
        var file = Path.Combine(root, "arrival.dat");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes.Add(new(file, false, now, SizeBytes: 4));
        source.SendMove(fixture.PathFor("outside.dat"), file);
        monitor.Tick(now.AddSeconds(2));
        var saved = PathIndex.Load(database);
        Assert.Contains(saved.Entries, e => e.Path == file);
        Assert.Equal(root, Assert.Single(saved.Roots));
        Assert.Contains(saved.MonitorGaps!, g => g.Root == root && g.Reason == "ReconciledWithoutEvents");
    }

    [Fact]
    public void FailedReconciliationAfterDrainingHintsRequiresRetryAndRecordsGap()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("interrupted.sqlite");
        var root = fixture.PathFor("fictional");
        var file = Path.Combine(root, "sample.dat");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        source.Nodes.Add(new(file, false, now, SizeBytes: 4));
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes[0] = new(file, false, now.AddSeconds(2), SizeBytes: 8);
        source.Send(file, IndexChangeKind.Modify);
        source.OnRead = () =>
        {
            source.OnRead = null;
            throw new InvalidDataException("Fictional interrupted listing.");
        };
        Assert.Throws<InvalidDataException>(() => monitor.Tick(now.AddSeconds(2)));
        monitor.Tick(now.AddSeconds(3));
        var saved = PathIndex.Load(database);
        Assert.Equal(8L, Assert.Single(saved.Entries, e => e.Path == file).SizeBytes);
        Assert.Contains(saved.MonitorGaps!, g => g.Root == root && g.Reason == "ReconciledWithoutEvents" &&
            g.FromUtc == now.AddSeconds(1) && g.UntilUtc == now.AddSeconds(3));
        var reads = source.Reads;
        monitor.Tick(now.AddSeconds(4));
        Assert.Equal(reads, source.Reads);
    }

    [Fact]
    public void RenameRequiresMatchingObservedMetadata()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("rename.sqlite");
        var root = fixture.PathFor("fictional");
        var old = Path.Combine(root, "old.dat");
        var target = Path.Combine(root, "new.dat");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        source.Nodes.Add(new(old, false, now, SizeBytes: 4));
        var index = PathIndex.ConfigureJournal(PathIndex.Build([root], source, now: now), [root], TimeSpan.FromDays(1), now);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes[0] = new(target, false, now, SizeBytes: 4);
        source.Send(old, IndexChangeKind.Move); // A missing destination cannot establish a rename.
        monitor.Tick(now.AddSeconds(2));
        Assert.Contains(PathIndex.Load(database).Entries, e => e.Path == target);
        Assert.Empty(PathIndex.ReadJournal(PathIndex.Load(database), now.AddSeconds(2)));
        var next = Path.Combine(root, "next.dat");
        source.Nodes[0] = new(next, false, now, SizeBytes: 4);
        source.SendMove(target, next);
        monitor.Tick(now.AddSeconds(3));
        Assert.Single(PathIndex.ReadJournal(PathIndex.Load(database), now.AddSeconds(3)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateOverflowInvalidatesEvidenceAtCheckpointEvenIfMonitorRestarts(bool offline)
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("restart.sqlite");
        var root = fixture.PathFor("fictional");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var link = Path.Combine(root, "Editor.lnk");
        var exe = Path.Combine(root, "Editor.exe");
        var other = Path.Combine(root, "Other.exe");
        var source = new ModelSource(root);
        source.Nodes.AddRange([new(link, false, now), new(exe, false, now), new(other, false, now)]);
        var index = PathIndex.Build([root], source, now: now);
        PathIndex.WriteDatabase(db, index with
        {
            Entries = index.Entries.Select(e => e.Path == link ? e with { Metadata = new(null, exe, null) }
                : e.Path == exe ? e with { Metadata = new(null, null, "PeEmpty") } : e).ToArray()
        }, null);
        using (var monitor = new IndexMonitor(db, source))
        {
            source.Offline = offline;
            source.OnRead = () => source.Send(null, IndexChangeKind.Offline);
            monitor.Tick(now.AddSeconds(1));
        }

        void CheckSavedEvidence(bool stale)
        {
            var saved = PathIndex.Load(db);
            Assert.Contains(saved.MonitorGaps!, g => g.Reason == "EventOverflow" && g.UntilUtc == now.AddSeconds(1));
            foreach (var path in new[] { exe, link })
            {
                var entry = saved.Entries.Single(e => e.Path == path);
                Assert.Equal(stale, entry.Stale);
                if (stale)
                    Assert.Equal(path == exe ? "PeEmpty" : exe,
                        entry.Metadata?.Issue ?? entry.Metadata?.ShortcutTarget);
                else
                {
                    Assert.Null(entry.Metadata);
                    Assert.Equal(MetadataAbsence.Invalidated, entry.MissingMetadata);
                }
            }
            Assert.Equal(MetadataAbsence.NotRequested, saved.Entries.Single(e => e.Path == other).MissingMetadata);
        }

        CheckSavedEvidence(offline);
        var restarted = new ModelSource(root);
        restarted.Nodes.AddRange(source.Nodes);
        using var next = new IndexMonitor(db, restarted);
        next.Tick(now.AddSeconds(2));
        CheckSavedEvidence(false);
    }

    [Fact]
    public void OverflowDuringReconciliationForcesAnotherScan()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("overflow.sqlite");
        var root = fixture.PathFor("fictional");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);
        using var monitor = new IndexMonitor(database, source);
        source.OnRead = () => { source.OnRead = null; source.Send(null, IndexChangeKind.Offline); };
        monitor.Tick(now.AddSeconds(1));
        Assert.Contains(PathIndex.Load(database).MonitorGaps!, g => g.Reason == "EventOverflow");
        var reads = source.Reads;
        monitor.Tick(now.AddSeconds(2));
        Assert.True(source.Reads > reads);
    }

    [Fact]
    public void ConcurrentScopeChangeCannotBeOverwrittenByReconciliation()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("scope.sqlite");
        var root = fixture.PathFor("fictional");
        var other = fixture.PathFor("other");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);
        using var monitor = new IndexMonitor(database, source);
        source.OnRead = () =>
        {
            source.OnRead = null;
            var replacement = PathIndex.Build([other], new ModelSource(other), now: now);
            PathIndex.Save(database, replacement);
        };
        Assert.Throws<IOException>(() => monitor.Tick(now.AddSeconds(1)));
        Assert.Equal(other, Assert.Single(PathIndex.Load(database).Roots));
        Assert.Null(PathIndex.Load(database).MonitorCheckpointUtc);
    }

    [Fact]
    public void HintsReconcileIncrementallyAndOfflineEvidenceSurvives()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var file = Path.Combine(root, "sample.dat");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelSource(root);
        source.Nodes.Add(new(file, false, now, SizeBytes: 10));
        var index = PathIndex.Build([root], source, now: now);
        PathIndex.WriteDatabase(database, index, null);
        using (var monitor = new IndexMonitor(database, source))
        {
            monitor.Tick(now.AddSeconds(1));
            source.Nodes[0] = new(file, false, now.AddSeconds(2), SizeBytes: 20);
            source.Send(file, IndexChangeKind.Modify);
            source.Send(file, IndexChangeKind.Modify);
            monitor.Tick(now.AddSeconds(3));
            Assert.Equal(20L, PathIndex.Load(database).Entries.Single(e => e.Path == file).SizeBytes);
            Assert.Null(PathIndex.Load(database).Journal);
            source.Offline = true;
            monitor.Tick(now.AddSeconds(4));
            Assert.True(PathIndex.Load(database).Entries.Single(e => e.Path == file).Stale);
            var reads = source.Reads;
            monitor.Tick(now.AddSeconds(5));
            Assert.Equal(reads, source.Reads);
            source.Offline = false;
            monitor.Tick(now.AddSeconds(6));
            Assert.False(PathIndex.Load(database).Entries.Single(e => e.Path == file).Stale);
            Assert.Contains(PathIndex.Coverage(database).MonitorGaps, g => g.Reason == "SourceUnavailable");
        }
        Assert.True(source.Disposed);
        using var restarted = new IndexMonitor(database, new ModelSource(root));
        restarted.Tick(now.AddSeconds(10));
        Assert.Contains(PathIndex.Coverage(database).MonitorGaps, g => g.Reason == "MonitorStopped" && g.UntilUtc == now.AddSeconds(10));
    }

    [Fact]
    public void LostNotificationsCauseListingWithoutInventingJournalEvents()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        var index = PathIndex.Build([root], source, now: now);
        index = PathIndex.ConfigureJournal(index, [root], TimeSpan.FromDays(1), now);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes.Add(new(Path.Combine(root, "missed.dat"), false, now, SizeBytes: 3));
        source.Send(null, IndexChangeKind.Offline);
        monitor.Tick(now.AddSeconds(2));
        var result = PathIndex.Load(database);
        Assert.Contains(result.Entries, e => e.Path.EndsWith("missed.dat", StringComparison.Ordinal));
        Assert.Empty(PathIndex.ReadJournal(result, now.AddSeconds(2)));
        Assert.Contains(result.MonitorGaps!, g => g.Reason == "EventOverflow");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SameStatHintsInvalidateOnlyDirectMetadataUnlessEventsWereLost(bool periodic, bool overflow)
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("metadata.sqlite");
        var root = fixture.PathFor("fictional");
        var now = DateTimeOffset.UtcNow.AddMinutes(-10);
        var exe = Path.Combine(root, "first.exe");
        var link = Path.Combine(root, "second.lnk");
        var other = Path.Combine(root, "other.exe");
        var source = new ModelSource(root);
        source.Nodes.AddRange([new(exe, false, now, SizeBytes: 4), new(link, false, now, SizeBytes: 4),
            new(other, false, now, SizeBytes: 4)]);
        var index = PathIndex.Build([root], source, now: now);
        index = index with { Entries = index.Entries.Select(e =>
            e.Path == exe || e.Path == other ? e with { Metadata = new(null, null, "PeEmpty") } :
            e.Path == link ? e with { Metadata = new(null, null, "ShortcutUnsupported") } : e).ToArray() };
        index = PathIndex.ConfigureJournal(index, [root], TimeSpan.FromDays(1), now);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Send(exe, IndexChangeKind.Modify);
        source.SendMove(link, exe);
        if (overflow) source.Send(null, IndexChangeKind.Offline);
        var checkpoint = periodic ? now.AddMinutes(6) : now.AddSeconds(2);
        monitor.Tick(checkpoint);
        var saved = PathIndex.Load(database);
        Assert.Null(Assert.Single(saved.Entries, e => e.Path == exe).Metadata);
        Assert.Null(Assert.Single(saved.Entries, e => e.Path == link).Metadata);
        var untouched = Assert.Single(saved.Entries, e => e.Path == other);
        if (overflow) Assert.Equal(MetadataAbsence.Invalidated, untouched.MissingMetadata);
        else Assert.Equal("PeEmpty", untouched.Metadata?.Issue);
        Assert.Empty(PathIndex.ReadJournal(saved, checkpoint));
    }

    [Fact]
    public void VerifiedExecutableChangesStillProduceIncrementalJournalEvents()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("incremental.sqlite");
        var root = fixture.PathFor("fictional");
        var exe = Path.Combine(root, "first.exe");
        var moved = Path.Combine(root, "moved.exe");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var source = new ModelSource(root);
        source.Nodes.Add(new(exe, false, now, SizeBytes: 4));
        var index = PathIndex.ConfigureJournal(PathIndex.Build([root], source, now: now), [root], TimeSpan.FromDays(1), now);
        index = index with { Entries = index.Entries.Select(e =>
            e.Path == exe ? e with { Metadata = new(null, null, "PeEmpty") } : e).ToArray() };
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Nodes[0] = new(exe, false, now.AddSeconds(2), SizeBytes: 5);
        source.Send(exe, IndexChangeKind.Modify);
        monitor.Tick(now.AddSeconds(2));
        source.Nodes[0] = new(moved, false, now.AddSeconds(2), SizeBytes: 5);
        source.SendMove(exe, moved);
        monitor.Tick(now.AddSeconds(3));
        var saved = PathIndex.Load(database);
        var journal = PathIndex.ReadJournal(saved, now.AddSeconds(3));
        Assert.Equal(2, journal.Length);
        Assert.Contains(journal, e => e.Kind == IndexChangeKind.Modify && e.Path == exe);
        Assert.Contains(journal, e => e.Kind == IndexChangeKind.Move && e.Destination == moved);
        Assert.Null(Assert.Single(saved.Entries, e => e.Path == moved).Metadata);
    }
}

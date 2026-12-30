using CORE.Indexing;
using System.Collections.Concurrent;
using System.Text.Json;

namespace CORE.Plugins.Monitoring;

/// <summary>Explicit, cancellable monitoring of the roots already saved in a SQLite index.</summary>
public sealed class IndexMonitor : IDisposable
{
    private readonly string path;
    private readonly IMonitorSource source;
    private readonly Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata;
    private bool metadataRefreshRequired = true;
    private string[] roots;
    private readonly bool allVolumes;
    private string? topologySignature;
    private bool topologyUnresolved;
    private string scope;
    private readonly ConcurrentQueue<MonitorHint> hints = new();
    // Keep invalidations until a reconciliation commits, including across cancellation.
    private readonly HashSet<string> metadataInvalidations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> unavailable = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MonitorGap> gaps;
    private int queued;
    private int lost;
    private DateTimeOffset lastCheckpoint;
    private DateTimeOffset lastReconcile;
    private bool started;
    private string[] rebound = [];

    public IndexMonitor(string path) : this(path, false) { }

    public IndexMonitor(string path, bool metadata) : this(path,
        new WindowsMonitorSource(PathIndex.Status(path).Header), metadata ? PathIndex.MonitorReadMetadata : null) { }

    public IndexMonitor(string path, IMonitorSource source) : this(path, source, null) { }

    public IndexMonitor(string path, IMonitorSource source,
        Func<PathIndexDocument, IndexEntry, IndexMetadata>? readMetadata)
    {
        this.path = Path.GetFullPath(path);
        this.source = source;
        this.readMetadata = readMetadata;
        var index = PathIndex.Status(path).Header;
        scope = PathIndex.MonitorScope(index);
        roots = index.Roots;
        allVolumes = index.AllVolumes && index.Topology != null;
        gaps = [.. index.MonitorGaps ?? []];
        lastCheckpoint = index.MonitorCheckpointUtc ?? index.RefreshedUtc;
        lastReconcile = lastCheckpoint;
    }

    private void Hint(MonitorHint hint)
    {
        if (hint.Path == null && hint.Kind == IndexChangeKind.Offline) { Interlocked.Exchange(ref lost, 1); return; }
        if (Interlocked.Increment(ref queued) > 4096)
        {
            Interlocked.Decrement(ref queued);
            Interlocked.Exchange(ref lost, 1);
            return;
        }
        hints.Enqueue(hint);
    }

    private void Gap(string root, DateTimeOffset from, DateTimeOffset until, string reason)
    {
        if (until <= from) return;
        var overlapping = gaps.Where(g => StringComparer.OrdinalIgnoreCase.Equals(g.Root, root) &&
            g.Reason == reason && g.UntilUtc >= from && g.FromUtc <= until).ToArray();
        foreach (var old in overlapping)
        {
            if (old.FromUtc < from) from = old.FromUtc;
            if (old.UntilUtc > until) until = old.UntilUtc;
            gaps.Remove(old);
        }
        gaps.Add(new(root, from, until, reason));
        if (gaps.Count > 256) gaps.RemoveAt(0);
    }

    /// <summary>Perform one monitoring cycle. Sources can be mocked without starting a watcher.</summary>
    public IReadOnlyList<MonitorNotice> Tick(DateTimeOffset now, CancellationToken cancellation = default)
    {
        try { return TickCore(now, cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A cancelled cycle may already have drained notifications. Reconcile on retry.
            Interlocked.Exchange(ref lost, 1);
            throw;
        }
    }

    private IReadOnlyList<MonitorNotice> TickCore(DateTimeOffset now, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        now = now.ToUniversalTime();
        if (now < lastCheckpoint) throw new InvalidOperationException("The clock moved backwards.");
        if (topologyUnresolved)
            foreach (var root in roots) Gap(root, lastCheckpoint, now, "TopologyUnresolved");
        bool reconcile = false;
        if (rebound.Length > 0)
        {
            metadataRefreshRequired = true;
            foreach (var root in rebound) Gap(root, lastCheckpoint, now, "SourceRebound");
            rebound = [];
            reconcile = true;
        }
        VolumeEnumeration? observation = null;
        string? observedSignature = null;
        if (allVolumes && source is IVolumeMonitorSource volumeReader)
        {
            observation = volumeReader.Enumerate(now);
            var signature = JsonSerializer.Serialize(observation.Volumes
                .OrderBy(v => v.Identity, StringComparer.OrdinalIgnoreCase)
                .Select(v => new { v.Identity, v.Available, Mounts = v.Mounts.Order(StringComparer.OrdinalIgnoreCase) }));
            if (signature != topologySignature)
            {
                reconcile = true;
            }
            observedSignature = signature;
        }
        if (!started)
        {
            foreach (var root in roots) Gap(root, lastCheckpoint, now, "MonitorStopped");
            started = true;
            reconcile = true;
        }
        var notices = source.Connect(roots, Hint);
        foreach (var notice in notices)
        {
            if (!roots.Contains(notice.Root, StringComparer.OrdinalIgnoreCase)) continue;
            if (notice.Status != "Watching")
            {
                if (!unavailable.ContainsKey(notice.Root))
                {
                    unavailable[notice.Root] = lastCheckpoint;
                    reconcile = true;
                }
                Gap(notice.Root, unavailable[notice.Root], now, "SourceUnavailable");
            }
            else if (unavailable.Remove(notice.Root, out var from))
            {
                metadataRefreshRequired = true;
                Gap(notice.Root, from, now, "SourceUnavailable");
                reconcile = true;
            }
        }
        if (Interlocked.Exchange(ref lost, 0) != 0)
        {
            metadataRefreshRequired = true;
            foreach (var root in roots) Gap(root, lastCheckpoint, now, "EventOverflow");
            reconcile = true;
        }
        var pending = new Dictionary<string, MonitorHint>(StringComparer.OrdinalIgnoreCase);
        while (hints.TryDequeue(out var hint))
        {
            Interlocked.Decrement(ref queued);
            if (hint.Path == null) { metadataRefreshRequired = true; reconcile = true; continue; }
            if (!roots.Any(r => PathIndex.MonitorWithin(hint.Path, r)) ||
                PathIndex.MonitorExcluded(hint.Path, path)) continue;
            void Invalidate(string candidate)
            {
                if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    candidate.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    metadataInvalidations.Add(candidate);
            }
            Invalidate(hint.Path);
            if (hint.Destination != null && (!roots.Any(r => PathIndex.MonitorWithin(hint.Destination, r)) ||
                PathIndex.MonitorExcluded(hint.Destination, path)))
            {
                reconcile = true;
                continue;
            }
            if (hint.Destination != null) Invalidate(hint.Destination);
            if (pending.TryGetValue(hint.Path, out var earlier) && earlier.Kind == IndexChangeKind.Create && hint.Kind == IndexChangeKind.Modify) continue;
            pending[hint.Path] = hint;
        }
        // A previous cancelled cycle may have drained hints before committing their invalidations.
        if (metadataInvalidations.Count > 0)
        {
            var destinations = pending.Values.Where(h => h.Destination != null)
                .Select(h => h.Destination!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (metadataInvalidations.Any(p => !pending.ContainsKey(p) && !destinations.Contains(p)))
                reconcile = true;
        }
        if (!reconcile)
        {
            var listings = new Dictionary<string, IReadOnlyList<IndexNode>>(StringComparer.OrdinalIgnoreCase);
            foreach (var hint in pending.Values)
            {
                try { if (!ApplyHint(hint, now, listings, cancellation)) { reconcile = true; break; } }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                { reconcile = true; break; }
            }
        }
        if (now - lastReconcile >= TimeSpan.FromMinutes(5)) reconcile = true;
        if (reconcile)
        {
            if (pending.Count > 0)
                foreach (var root in roots.Where(r => pending.Values.Any(h => h.Path != null &&
                    PathIndex.MonitorWithin(h.Path, r))))
                    Gap(root, lastCheckpoint, now, "ReconciledWithoutEvents");
            if (observation != null && source is IVolumeMonitorSource volumes)
            {
                try
                {
                    var header = PathIndex.MonitorReconcileVolumes(path, observation,
                        new CancellableSource(volumes.VerifiedSource(observation), cancellation), now, scope, cancellation,
                        metadataInvalidations, readMetadata, metadataRefreshRequired);
                    scope = PathIndex.MonitorScope(header);
                    topologySignature = observedSignature;
                    topologyUnresolved = false;
                    if (!roots.SequenceEqual(header.Roots, StringComparer.OrdinalIgnoreCase))
                    {
                        rebound = header.Roots.Except(roots, StringComparer.OrdinalIgnoreCase).ToArray();
                        roots = header.Roots;
                    }
                    volumes.Bind(header with { Entries = [] });
                    notices = source.Connect(roots, Hint);
                }
                catch (InvalidOperationException)
                {
                    // A reused mount or journal boundary cannot inherit the old index.
                    foreach (var root in roots) Gap(root, lastCheckpoint, now, "TopologyUnresolved");
                    PathIndex.MonitorReconcile(path, new CancellableSource(source, cancellation), now, scope, cancellation,
                        metadataInvalidations, readMetadata, metadataRefreshRequired);
                    topologyUnresolved = true;
                    topologySignature = observedSignature;
                }
            }
            else PathIndex.MonitorReconcile(path, new CancellableSource(source, cancellation), now, scope, cancellation,
                metadataInvalidations, readMetadata, metadataRefreshRequired);
            lastReconcile = now;
            metadataRefreshRequired = false;
        }
        metadataInvalidations.Clear();
        // A watcher can overflow while the listing is being rebuilt. Preserve the
        // uncertainty through this checkpoint and require another reconciliation.
        if (Interlocked.Exchange(ref lost, 0) != 0)
        {
            metadataRefreshRequired = true;
            foreach (var root in roots) Gap(root, lastCheckpoint, now, "EventOverflow");
            Interlocked.Exchange(ref lost, 1);
        }
        cancellation.ThrowIfCancellationRequested();
        scope = PathIndex.MonitorCheckpoint(path, gaps.ToArray(), now, scope,
            topologyUnresolved ? null : observation);
        lastCheckpoint = now;
        return notices;
    }

    // A notification is only a hint. Verify the parent listing before changing the index.
    private bool ApplyHint(MonitorHint hint, DateTimeOffset now, Dictionary<string, IReadOnlyList<IndexNode>> listings,
        CancellationToken cancellation)
    {
        var item = hint.Path!;
        var parent = Path.GetDirectoryName(item);
        if (parent == null || !roots.Any(r => PathIndex.MonitorWithin(parent, r))) return false;
        if (hint.Kind == IndexChangeKind.Move)
        {
            if (hint.Destination is not { } target || Path.GetDirectoryName(target) is not { } targetParent ||
                !roots.Any(r => PathIndex.MonitorWithin(targetParent, r))) return false;
            var moveOld = PathIndex.MonitorLookup(path, item, scope, out var moveRevision);
            if (moveOld == null || moveOld.IsDirectory || moveOld.Stale) return false;
            var from = source.ReadDirectory(parent);
            var to = StringComparer.OrdinalIgnoreCase.Equals(parent, targetParent) ? from : source.ReadDirectory(targetParent);
            if (!ValidListing(from, parent) || !ValidListing(to, targetParent)) return false;
            var moveNode = to.SingleOrDefault(n => StringComparer.OrdinalIgnoreCase.Equals(n.Path, target));
            if (from.Any(n => StringComparer.OrdinalIgnoreCase.Equals(n.Path, item)) ||
                moveNode == null || moveNode.IsDirectory || moveNode.IsRedirect ||
                moveNode.LastWriteUtc != moveOld.LastWriteUtc || moveNode.SizeBytes != moveOld.SizeBytes) return false;
            cancellation.ThrowIfCancellationRequested();
            PathIndex.ApplyDatabase(path, [new(IndexChangeKind.Move, item, Destination: target)], now, moveRevision,
                readMetadata, cancellation);
            return true;
        }
        if (!listings.TryGetValue(parent, out var listing))
        {
            listing = source.ReadDirectory(parent);
            if (!ValidListing(listing, parent)) return false;
            listings.Add(parent, listing);
        }
        var matches = listing.Where(n => StringComparer.OrdinalIgnoreCase.Equals(n.Path, item)).ToArray();
        if (matches.Length > 1 || matches.Any(n => n.IsRedirect)) return false;
        var old = PathIndex.MonitorLookup(path, item, scope, out var revision);
        var node = matches.FirstOrDefault();
        IndexChange change;
        if (node == null)
        {
            if (old == null) return true;
            if (old.IsDirectory || hint.Kind != IndexChangeKind.Delete) return false;
            change = new(IndexChangeKind.Delete, item);
        }
        else
        {
            if (node.IsDirectory || old?.IsDirectory == true || old?.Stale == true) return false;
            // Equal stat values cannot establish that cached content evidence is unchanged.
            if (old != null && old.LastWriteUtc == node.LastWriteUtc && old.SizeBytes == node.SizeBytes &&
                !(readMetadata != null && IsMetadataCandidate(item)))
                return old.Metadata == null;
            if (old == null && hint.Kind != IndexChangeKind.Create ||
                old != null && hint.Kind != IndexChangeKind.Modify) return false;
            change = new(old == null ? IndexChangeKind.Create : IndexChangeKind.Modify, item, node);
        }
        cancellation.ThrowIfCancellationRequested();
        PathIndex.ApplyDatabase(path, [change], now, revision, readMetadata, cancellation);
        return true;
    }

    private static bool IsMetadataCandidate(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    private static bool ValidListing(IReadOnlyList<IndexNode> listing, string parent) =>
        !listing.Any(n => n == null || !PathIndex.MonitorWithin(n.Path, parent) ||
            !StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(n.Path), parent) ||
            n.SizeBytes < 0 || n.IsDirectory && n.SizeBytes != null) &&
        listing.Select(n => n.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == listing.Count;

    public void Run(CancellationToken cancellation, Action<MonitorNotice>? report = null)
    {
        string? previous = null;
        while (!cancellation.IsCancellationRequested)
        {
            var notices = Tick(DateTimeOffset.UtcNow, cancellation);
            var signature = string.Join("\n", notices.Select(n => n.Root + "|" + n.Status));
            if (signature != previous) foreach (var notice in notices) report?.Invoke(notice);
            previous = signature;
            if (cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(15))) break;
        }
    }

    private sealed class CancellableSource(IPathIndexSource inner, CancellationToken cancellation) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            cancellation.ThrowIfCancellationRequested();
            var listing = inner.ReadDirectory(path);
            cancellation.ThrowIfCancellationRequested();
            return listing;
        }
    }

    public void Dispose() => source.Dispose();
}

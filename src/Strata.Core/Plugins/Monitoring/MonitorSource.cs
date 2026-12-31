using CORE.Indexing;

namespace CORE.Plugins.Monitoring;

public sealed record MonitorGap(string Root, DateTimeOffset FromUtc, DateTimeOffset UntilUtc, string Reason);
public sealed record MonitorNotice(string Root, string Status);
public sealed record MonitorHint(string? Path, IndexChangeKind Kind, string? Destination = null);

/// <summary>Sources provide hints only. Directory listings establish the actual indexed state.</summary>
public interface IMonitorSource : IPathIndexSource, IDisposable
{
    IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify);
}

public interface IVolumeMonitorSource : IMonitorSource, IVolumeTopologySource
{
    IPathIndexSource VerifiedSource(VolumeEnumeration observation);
    void Bind(PathIndexDocument header);
}

// Each registration owns its failure flag. Late errors from disposed registrations
// cannot invalidate a replacement registered under the same root.
internal sealed class MonitorRegistrations : IDisposable
{
    private sealed class Registration
    {
        private readonly object gate = new();
        private bool failed;
        private bool active;
        private bool retired;
        private readonly List<MonitorHint> pending = new();
        private bool overflow;
        public IDisposable? Resource;
        public bool Failed { get { lock (gate) return failed; } }
        public void Publish(MonitorHint hint, Action<MonitorHint> notify)
        {
            lock (gate)
            {
                if (retired) return;
                if (hint.Kind == IndexChangeKind.Offline) failed = true;
                if (active) notify(hint);
                else if (pending.Count < 256) pending.Add(hint);
                else overflow = true;
            }
        }
        public void Activate(Action<MonitorHint> notify)
        {
            lock (gate)
            {
                active = true;
                if (overflow) notify(new(null, IndexChangeKind.Offline));
                else foreach (var hint in pending) notify(hint);
                pending.Clear();
            }
        }
        public void Retire() { lock (gate) retired = true; }
    }

    private readonly Dictionary<string, Registration> entries = new(StringComparer.OrdinalIgnoreCase);

    public void Retain(Func<string, bool> keep)
    {
        foreach (var root in entries.Keys.ToArray())
            if (!keep(root)) Remove(root);
    }

    public void Connect(string root, Action<MonitorHint> notify,
        Func<Action<MonitorHint>, IDisposable> create)
    {
        if (entries.TryGetValue(root, out var existing))
        {
            if (!existing.Failed) return;
            Remove(root);
        }
        var registration = new Registration();
        try { registration.Resource = create(hint => registration.Publish(hint, notify)); }
        catch { registration.Retire(); throw; }
        entries.Add(root, registration);
        registration.Activate(notify);
    }

    public void Remove(string root)
    {
        if (entries.Remove(root, out var registration))
        {
            registration.Retire();
            registration.Resource?.Dispose();
        }
    }

    public void Dispose() => Retain(_ => false);
}

internal sealed class WindowsMonitorSource(PathIndexDocument index) : IVolumeMonitorSource
{
    private readonly MonitorRegistrations watchers = new();
    private PathIndexDocument saved = index;
    public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
        new WindowsVolumeTopologySource().Enumerate(observedUtc);
    public IPathIndexSource VerifiedSource(VolumeEnumeration observation) => PathIndex.MonitorVerifiedSource(observation);
    public void Bind(PathIndexDocument header)
    {
        watchers.Retain(root => header.Roots.Contains(root, StringComparer.OrdinalIgnoreCase) &&
            VolumeTopology.SameVolume(root, saved.Topology, header.Topology!));
        saved = header;
    }

    private bool Available(string path)
    {
        if (saved.Topology == null) return true;
        var owner = saved.Topology.Volumes.SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
            .Where(x => PathIndex.MonitorWithin(path, x.Mount))
            .OrderByDescending(x => x.Mount.Length).FirstOrDefault();
        return owner.Volume != null &&
            WindowsVolumeTopologySource.Matches(owner.Mount, owner.Volume.Identity);
    }

    public IReadOnlyList<IndexNode> ReadDirectory(string path)
    {
        if (!Available(path)) throw new DriveNotFoundException();
        var children = PathIndex.MonitorReadDirectory(path);
        if (!Available(path)) throw new DriveNotFoundException();
        return children;
    }

    public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify)
    {
        var notices = new List<MonitorNotice>();
        foreach (var root in roots)
        {
            try
            {
                if (!Available(root)) throw new DriveNotFoundException();
                PathIndex.MonitorEnsureDirectory(root);
                watchers.Connect(root, notify, publish =>
                {
                    var watcher = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                            NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    watcher.Created += (_, e) => publish(new(e.FullPath, IndexChangeKind.Create));
                    watcher.Changed += (_, e) => publish(new(e.FullPath, IndexChangeKind.Modify));
                    watcher.Deleted += (_, e) => publish(new(e.FullPath, IndexChangeKind.Delete));
                    watcher.Renamed += (_, e) => publish(new(e.OldFullPath, IndexChangeKind.Move, e.FullPath));
                    watcher.Error += (_, _) => publish(new(null, IndexChangeKind.Offline));
                    try { watcher.EnableRaisingEvents = true; return watcher; }
                    catch { watcher.Dispose(); throw; }
                });
                notices.Add(new(root, "Watching"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watchers.Remove(root);
                notices.Add(new(root, "Unavailable"));
            }
        }
        return notices;
    }

    public void Dispose()
    {
        watchers.Dispose();
    }
}

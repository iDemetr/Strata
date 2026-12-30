using CORE.Indexing;
using System.Collections.Concurrent;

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

internal sealed class WindowsMonitorSource(PathIndexDocument index) : IVolumeMonitorSource
{
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> failed = new(StringComparer.OrdinalIgnoreCase);
    private PathIndexDocument saved = index;
    public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
        new WindowsVolumeTopologySource().Enumerate(observedUtc);
    public IPathIndexSource VerifiedSource(VolumeEnumeration observation) => PathIndex.MonitorVerifiedSource(observation);
    public void Bind(PathIndexDocument header)
    {
        foreach (var root in watchers.Keys.ToArray())
        {
            if (header.Roots.Contains(root, StringComparer.OrdinalIgnoreCase) &&
                VolumeTopology.SameVolume(root, saved.Topology, header.Topology!)) continue;
            watchers[root].Dispose();
            watchers.Remove(root);
        }
        saved = header;
        failed.Clear();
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
        return PathIndex.MonitorReadDirectory(path);
    }

    public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify)
    {
        var notices = new List<MonitorNotice>();
        foreach (var root in roots)
        {
            if (failed.TryRemove(root, out _) && watchers.Remove(root, out var broken)) broken.Dispose();
            try
            {
                if (!Available(root)) throw new DriveNotFoundException();
                PathIndex.MonitorEnsureDirectory(root);
                if (!watchers.ContainsKey(root))
                {
                    var watcher = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                            NotifyFilters.LastWrite | NotifyFilters.Size
                    };
                    watcher.Created += (_, e) => notify(new(e.FullPath, IndexChangeKind.Create));
                    watcher.Changed += (_, e) => notify(new(e.FullPath, IndexChangeKind.Modify));
                    watcher.Deleted += (_, e) => notify(new(e.FullPath, IndexChangeKind.Delete));
                    watcher.Renamed += (_, e) => notify(new(e.OldFullPath, IndexChangeKind.Move, e.FullPath));
                    watcher.Error += (_, _) => { failed[root] = true; notify(new(null, IndexChangeKind.Offline)); };
                    try { watcher.EnableRaisingEvents = true; watchers.Add(root, watcher); }
                    catch { watcher.Dispose(); throw; }
                }
                notices.Add(new(root, "Watching"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (watchers.Remove(root, out var watcher)) watcher.Dispose();
                notices.Add(new(root, "Unavailable"));
            }
        }
        return notices;
    }

    public void Dispose()
    {
        foreach (var watcher in watchers.Values) watcher.Dispose();
        watchers.Clear();
    }
}

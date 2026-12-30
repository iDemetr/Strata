namespace CORE.Indexing;

/// <summary>A volume identity is independent of its current mount paths.</summary>
public sealed record VolumeObservation(string Identity, string[] Mounts, bool Available = true,
    string? Reason = null);
public sealed record VolumeEnumeration(VolumeObservation[] Volumes, string[] Failures);
public interface IVolumeTopologySource
{
    VolumeEnumeration Enumerate(DateTimeOffset observedUtc);
}
public sealed record IndexedVolume(string Identity, string[] Mounts, string? Root, bool Available,
    DateTimeOffset LastObservedUtc, string? Reason);
public sealed record VolumeTopology(DateTimeOffset EnumeratedUtc, IndexedVolume[] Volumes, string[] Failures)
{
    internal static VolumeTopology Reconcile(VolumeEnumeration observation, VolumeTopology? previous,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Volumes == null || observation.Failures == null ||
            observation.Failures.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid volume enumeration.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<IndexedVolume>();
        foreach (var volume in observation.Volumes)
        {
            if (volume == null || string.IsNullOrWhiteSpace(volume.Identity) || !ids.Add(volume.Identity) ||
                volume.Mounts == null || volume.Mounts.Any(p => !PathIndex.VolumeCanonical(p)))
                throw new InvalidDataException("Invalid volume observation.");
            var aliases = volume.Mounts.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            if (aliases.Any(p => !mounts.Add(p))) throw new InvalidDataException("Conflicting volume mounts.");
            result.Add(new(volume.Identity, aliases, aliases.FirstOrDefault(),
                volume.Available && aliases.Length > 0, now, volume.Reason));
        }
        // A failed mount query may still identify a previously observed volume.
        // Retain its former paths as unavailable unless another volume claimed them.
        for (var i = 0; i < result.Count; i++)
        {
            var current = result[i];
            if (current.Mounts.Length != 0 || current.Available) continue;
            var old = previous?.Volumes.FirstOrDefault(v =>
                StringComparer.OrdinalIgnoreCase.Equals(v.Identity, current.Identity));
            if (old == null) continue;
            var retained = old.Mounts.Where(p => mounts.Add(p)).ToArray();
            result[i] = current with { Mounts = retained, Root = retained.FirstOrDefault(),
                LastObservedUtc = old.LastObservedUtc };
        }
        foreach (var old in previous?.Volumes ?? [])
        {
            if (ids.Contains(old.Identity)) continue;
            // Do not assign an offline volume to a path now occupied by another volume.
            var remaining = old.Mounts.Where(p => !mounts.Contains(p)).ToArray();
            result.Add(old with { Mounts = remaining, Root = remaining.FirstOrDefault(), Available = false,
                Reason = "NotObserved" });
        }
        return new(now, result.OrderBy(v => v.Identity, StringComparer.OrdinalIgnoreCase).ToArray(),
            observation.Failures);
    }

    internal static bool SameVolume(string path, VolumeTopology? before, VolumeTopology after)
    {
        var a = Owner(path, before).Volume;
        var b = Owner(path, after).Volume;
        return a != null && b != null && StringComparer.OrdinalIgnoreCase.Equals(a.Identity, b.Identity);
    }

    private static (IndexedVolume? Volume, string? Mount) Owner(string path, VolumeTopology? topology) =>
        topology?.Volumes.SelectMany(v => v.Mounts.Select(m => (Volume: (IndexedVolume?)v, Mount: (string?)m)))
            .Where(x => PathIndex.VolumeWithin(path, x.Mount!))
            .OrderByDescending(x => x.Mount!.Length).FirstOrDefault() ?? default;

    internal static IndexEntry? Rebase(IndexEntry entry, VolumeTopology? before, VolumeTopology after)
    {
        var (old, mount) = Owner(entry.Path, before);
        if (old == null || mount == null) return null;
        var current = after.Volumes.FirstOrDefault(v =>
            StringComparer.OrdinalIgnoreCase.Equals(v.Identity, old.Identity));
        if (current?.Root == null) return null;
        var relative = Path.GetRelativePath(mount, entry.Path);
        var path = relative == "." ? current.Root : Path.GetFullPath(Path.Combine(current.Root, relative));
        if (!StringComparer.OrdinalIgnoreCase.Equals(Owner(path, after).Volume?.Identity, current.Identity)) return null;
        return StringComparer.OrdinalIgnoreCase.Equals(path, entry.Path) ? entry :
            entry with { Path = path, Metadata = null, Stale = true };
    }

    internal bool Valid()
    {
        if (EnumeratedUtc == default || Volumes == null || Failures == null ||
            Failures.Any(string.IsNullOrWhiteSpace)) return false;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in Volumes)
        {
            if (v == null || string.IsNullOrWhiteSpace(v.Identity) || !ids.Add(v.Identity) ||
                v.Mounts == null || v.LastObservedUtc == default || v.LastObservedUtc > EnumeratedUtc ||
                v.Mounts.Any(p => !PathIndex.VolumeCanonical(p) || !mounts.Add(p)) ||
                (v.Root == null ? v.Mounts.Length != 0 || v.Available :
                    !v.Mounts.Contains(v.Root, StringComparer.OrdinalIgnoreCase))) return false;
        }
        return true;
    }
}

public static partial class PathIndex
{
    internal static bool VolumeCanonical(string? path) => Canonical(path);
    internal static bool VolumeWithin(string path, string root) => Within(path, root);
}

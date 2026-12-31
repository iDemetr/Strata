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
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? MappingChangedUtc { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal DateTimeOffset MappingSinceUtc => MappingChangedUtc ?? EnumeratedUtc;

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
        var topology = new VolumeTopology(now, result.OrderBy(v => v.Identity, StringComparer.OrdinalIgnoreCase).ToArray(),
            observation.Failures);
        return topology with
        {
            MappingChangedUtc = previous != null && previous.Valid() && now >= previous.EnumeratedUtc &&
                SameMapping(previous, topology) ? previous.MappingSinceUtc : now
        };
    }

    private static bool SameMapping(VolumeTopology before, VolumeTopology after)
    {
        if (before.Volumes.Length != after.Volumes.Length) return false;
        var volumes = before.Volumes.ToDictionary(v => v.Identity, StringComparer.OrdinalIgnoreCase);
        foreach (var volume in after.Volumes)
        {
            if (!volumes.TryGetValue(volume.Identity, out var old) || old.Available != volume.Available ||
                !StringComparer.OrdinalIgnoreCase.Equals(old.Root, volume.Root) ||
                !new HashSet<string>(old.Mounts, StringComparer.OrdinalIgnoreCase).SetEquals(volume.Mounts))
                return false;
        }
        return true;
    }

    private sealed class MountLookup(VolumeTopology? topology)
    {
        private readonly (IndexedVolume Volume, string Mount)[] mounts = (topology?.Volumes ?? [])
            .SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
            .OrderByDescending(x => x.Mount.Length).ToArray();

        internal (IndexedVolume? Volume, string? Mount) Owner(string path)
        {
            foreach (var item in mounts)
                if (PathIndex.VolumeWithin(path, item.Mount)) return item;
            return default;
        }
    }

    internal sealed class Rebaser
    {
        private readonly MountLookup before;
        private readonly MountLookup after;
        private readonly Dictionary<string, IndexedVolume> current;

        internal Rebaser(VolumeTopology? before, VolumeTopology after)
        {
            this.before = new(before);
            this.after = new(after);
            current = after.Volumes.ToDictionary(v => v.Identity, StringComparer.OrdinalIgnoreCase);
        }

        internal IndexEntry? Rebase(IndexEntry entry)
        {
            var (old, mount) = before.Owner(entry.Path);
            if (old == null || mount == null || !current.TryGetValue(old.Identity, out var volume) ||
                volume.Root == null) return null;
            if (StringComparer.OrdinalIgnoreCase.Equals(mount, volume.Root) &&
                StringComparer.OrdinalIgnoreCase.Equals(after.Owner(entry.Path).Volume?.Identity, volume.Identity))
                return entry;
            var relative = Path.GetRelativePath(mount, entry.Path);
            var path = relative == "." ? volume.Root : Path.GetFullPath(Path.Combine(volume.Root, relative));
            if (!StringComparer.OrdinalIgnoreCase.Equals(after.Owner(path).Volume?.Identity, volume.Identity)) return null;
            return StringComparer.OrdinalIgnoreCase.Equals(path, entry.Path) ? entry :
                entry with { Path = path, Metadata = null, Stale = true };
        }
    }

    internal static bool SameVolume(string path, VolumeTopology? before, VolumeTopology after)
    {
        return new VolumeComparison(before, after).SameVolume(path);
    }

    internal sealed class VolumeComparison(VolumeTopology? before, VolumeTopology after)
    {
        private readonly MountLookup oldMounts = new(before);
        private readonly MountLookup newMounts = new(after);

        internal bool SameVolume(string path)
        {
            var a = oldMounts.Owner(path).Volume;
            var b = newMounts.Owner(path).Volume;
            return a != null && b != null && StringComparer.OrdinalIgnoreCase.Equals(a.Identity, b.Identity);
        }

    }

    internal bool Valid()
    {
        if (EnumeratedUtc == default || MappingChangedUtc is { } changed && (changed == default || changed > EnumeratedUtc) ||
            Volumes == null || Failures == null ||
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

    // Resolve only against the saved topology. Availability does not affect the
    // location of a retained (possibly stale) observation.
    internal static string ResolveSavedScope(PathIndexDocument index, string scope) =>
        new SavedScopeResolver(index).Resolve(scope);

    internal sealed class SavedScopeResolver
    {
        private readonly HashSet<string> roots;
        private readonly DateTimeOffset mappingSince;
        private readonly (IndexedVolume Volume, string Mount)[] mounts;

        internal SavedScopeResolver(PathIndexDocument index)
        {
            ArgumentNullException.ThrowIfNull(index);
            roots = index.Roots.ToHashSet(Paths);
            if (!index.AllVolumes || index.Topology == null)
            {
                mounts = [];
                return;
            }
            var topology = index.Topology;
            mappingSince = topology.MappingSinceUtc;
            if (!topology.Valid() || !roots.SetEquals(
                    topology.Volumes.Where(v => v.Root != null).Select(v => v.Root!)))
                throw new InvalidDataException("Invalid saved volume topology.");
            mounts = topology.Volumes.SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
                .OrderByDescending(m => m.Mount.Length).ToArray();
        }

        internal string Resolve(string scope) => Resolve(scope, out _);

        internal string Resolve(string scope, out bool available, Func<string, bool>? blocked = null) =>
            Resolve(scope, out available, out _, blocked);

        internal bool ObservationCurrent(string raw, string resolved, DateTimeOffset seenUtc) =>
            seenUtc >= mappingSince || Paths.Equals(Path.TrimEndingDirectorySeparator(raw), resolved);

        // A source can name a different mount of the indexed volume. Reject gaps at
        // every step, including intermediate mounts in a nested alias chain.
        internal bool TryResolveObservation(string path, DateTimeOffset observedUtc,
            Func<string, bool> blocked, out string resolved)
        {
            resolved = Path.TrimEndingDirectorySeparator(path);
            if (!Canonical(resolved)) return false;
            try
            {
                resolved = Resolve(resolved, out var available, out _, blocked);
                return available && ObservationCurrent(path, resolved, observedUtc);
            }
            catch (InvalidDataException) { return false; }
        }

        internal bool SameTarget(SavedScopeResolver next, string path)
        {
            try
            {
                var before = Resolve(path, out var wasAvailable, out var oldVolume);
                var after = next.Resolve(path, out var available, out var newVolume);
                return wasAvailable == available && Paths.Equals(oldVolume, newVolume) && Paths.Equals(before, after);
            }
            catch (InvalidDataException) { return false; }
        }

        internal (IndexedVolume? Volume, string? Mount) Owner(string path)
        {
            foreach (var mount in mounts)
                if (Within(path, mount.Mount)) return mount;
            return default;
        }

        private string Resolve(string scope, out bool available, out string? identity, Func<string, bool>? blocked = null)
        {
            if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical scope.", nameof(scope));
            identity = null;
            available = blocked?.Invoke(scope) != true;
            if (mounts.Length == 0) return scope;
            HashSet<string>? visited = null;
            var path = scope;
            while (true)
            {
                var owner = Owner(path);
                if (owner.Volume == null || owner.Mount == null)
                {
                    if (visited != null) throw new InvalidDataException("Unresolved saved volume alias.");
                    return path;
                }
                available &= owner.Volume.Available;
                identity = owner.Volume.Identity;
                var root = owner.Volume.Root;
                if (root == null || !roots.Contains(root))
                    throw new InvalidDataException("Unindexed saved volume alias.");
                if (Paths.Equals(owner.Mount, root))
                {
                    if (!Within(path, root)) throw new InvalidDataException("Invalid saved volume scope.");
                    return path;
                }
                visited ??= new HashSet<string>(Paths);
                if (!visited.Add(owner.Mount)) throw new InvalidDataException("Cyclic saved volume aliases.");

                // Repeat lookup after rebasing to account for nested mounts.
                var relative = path.Length == owner.Mount.Length ? "" :
                    path[(owner.Mount.Length + (Path.EndsInDirectorySeparator(owner.Mount) ? 0 : 1))..];
                path = relative.Length == 0 ? root : Path.Combine(root, relative);
                if (!Canonical(path) || !Within(path, root))
                    throw new InvalidDataException("Invalid saved volume alias.");
                if (blocked?.Invoke(path) == true) available = false;
            }
        }
    }
}

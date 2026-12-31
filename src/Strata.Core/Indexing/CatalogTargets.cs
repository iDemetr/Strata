using CORE.Library;

namespace CORE.Indexing;

public static partial class PathIndex
{
    internal sealed record CatalogTargetPath(CatalogEntry Entry, string Recorded, string Directory,
        string Executable, string? AliasMount, string? VolumeIdentity);

    // Both hashing and card projection must reject competing catalog IDs, even
    // when the two entries use different mount names for the same file.
    internal static IEnumerable<CatalogTargetPath> CatalogTargets(PathIndexDocument index,
        ProductCatalog catalog, SavedScopeResolver scopes, Func<string, bool> blocked)
    {
        var candidates = new List<CatalogTargetPath>();
        var seen = new HashSet<string>(Paths);
        var ambiguous = new HashSet<string>(Paths);
        foreach (var entry in catalog.Entries)
        {
            var relative = entry.Executable.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative)) continue;
            var recorded = Path.Combine(entry.Path, relative);
            if (!scopes.TryResolveObservation(recorded, index.RefreshedUtc, _ => false, out var executable)) continue;
            if (!seen.Add(executable)) ambiguous.Add(executable);
            if (blocked(recorded) || blocked(executable) ||
                !scopes.TryResolveObservation(entry.Path, index.RefreshedUtc, blocked, out var directory) ||
                !Paths.Equals(Path.Combine(directory, relative), executable)) continue;

            if (Paths.Equals(recorded, executable))
            {
                candidates.Add(new(entry, recorded, directory, executable, null, null));
                continue;
            }

            // Only a direct alias of the same volume can be checked with one
            // additional mount probe. Never infer identity across nested mounts.
            var owner = scopes.Owner(recorded);
            if (owner.Mount == null || owner.Volume?.Root == null || !Within(entry.Path, owner.Mount) ||
                scopes.Owner(executable).Volume != owner.Volume ||
                !Paths.Equals(Path.GetRelativePath(owner.Mount, recorded),
                    Path.GetRelativePath(owner.Volume.Root, executable))) continue;
            candidates.Add(new(entry, recorded, directory, executable, owner.Mount, owner.Volume.Identity));
        }
        return candidates.Where(c => !ambiguous.Contains(c.Executable));
    }
}

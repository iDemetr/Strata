namespace CORE.Library;

public static partial class CatalogStore
{
    /// <summary>Relink only after explicit user confirmation. Never infer identity from a path or name.</summary>
    public static CatalogEntry Relink(string path, Guid id, string newFolder, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit relink confirmation is required.");
        newFolder = FullFolder(newFolder);
        CatalogEntry? updated = null;
        Change(path, entries =>
        {
            var index = Array.FindIndex(entries, e => e.Id == id);
            if (index < 0) throw new ArgumentException("Unknown catalog ID.");
            var current = entries[index];
            var status = Check(current);
            if (status is not (CatalogStatus.Missing or CatalogStatus.Changed) ||
                !OldLocationCanBeChecked(current.Path))
                throw new InvalidOperationException("Old location is available or cannot be checked reliably.");
            if (Paths.Equals(current.Path, newFolder))
                throw new InvalidOperationException("Select a different folder.");
            var relative = ValidateExecutable(newFolder, current.Executable);
            if (!Paths.Equals(Hash(Path.Combine(newFolder, relative)), current.Sha256))
                throw new InvalidOperationException("The selected executable does not match the recorded copy.");
            foreach (var target in AllTargets(current))
            {
                var targetPath = ValidateExecutable(newFolder, target.Executable);
                if (!Paths.Equals(Hash(Path.Combine(newFolder, targetPath)), target.Sha256))
                    throw new InvalidOperationException("A registered target does not match the recorded copy.");
                EnsureTargetFree(entries, id, newFolder, targetPath, target.Sha256);
            }
            updated = current with
            {
                Path = newFolder,
                Executable = relative,
                Folders = current.Folders.Select(f => f with { Path = Rebase(f.Path, current.Path, newFolder) }).ToArray(),
                Exclusions = current.Exclusions.Select(p => Rebase(p, current.Path, newFolder)).ToArray()
            };
            if (updated.Folders.Select(f => f.Path).Distinct(Paths).Count() != updated.Folders.Length ||
                updated.Exclusions.Distinct(Paths).Count() != updated.Exclusions.Length)
                throw new InvalidOperationException("Relink would merge existing folder choices. Resolve them before relinking.");
            var result = entries.ToArray();
            result[index] = updated;
            return result;
        });
        return updated!;
    }

    public static CatalogEntry LinkFolder(string path, Guid id, string folder, string role) =>
        UpdateChoices(path, id, entry =>
        {
            var link = new CatalogFolder(FullFolder(folder), RequiredText(role));
            return entry with { Folders = [.. entry.Folders.Where(f => !Paths.Equals(f.Path, link.Path)), link] };
        });

    public static CatalogEntry UnlinkFolder(string path, Guid id, string folder) =>
        UpdateChoices(path, id, entry => entry with
        {
            Folders = entry.Folders.Where(f => !Paths.Equals(f.Path, FullFolder(folder))).ToArray()
        });

    public static CatalogEntry SetExclusion(string path, Guid id, string folder, bool excluded) =>
        UpdateChoices(path, id, entry =>
        {
            var full = FullFolder(folder);
            var others = entry.Exclusions.Where(p => !Paths.Equals(p, full));
            return entry with { Exclusions = excluded ? [.. others, full] : others.ToArray() };
        });

    /// <summary>Exclusions mask a folder and its descendants for this copy only.</summary>
    public static bool IsExcluded(CatalogEntry entry, string folder)
        => IsExcluded(entry.Exclusions, folder);

    public static bool IsExcluded(IEnumerable<string> exclusions, string folder)
    {
        if (exclusions is string[] { Length: 0 }) return false;
        var full = FullFolder(folder);
        return exclusions.Any(root => Paths.Equals(full, root) ||
            full.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
    }

    private static CatalogEntry UpdateChoices(string path, Guid id, Func<CatalogEntry, CatalogEntry> edit)
    {
        CatalogEntry? updated = null;
        Change(path, entries =>
        {
            var index = Array.FindIndex(entries, e => e.Id == id);
            if (index < 0) throw new ArgumentException("Unknown catalog ID.");
            if (Check(entries[index]) != CatalogStatus.Available)
                throw new InvalidOperationException("Copy is not available; its metadata was not changed.");
            updated = edit(entries[index]);
            var result = entries.ToArray();
            result[index] = updated;
            return result;
        });
        return updated!;
    }

    private static string FullFolder(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    internal static string Rebase(string path, string oldRoot, string newRoot)
    {
        if (Paths.Equals(path, oldRoot)) return newRoot;
        var prefix = Path.EndsInDirectorySeparator(oldRoot) ? oldRoot : oldRoot + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(newRoot, path[prefix.Length..]) : path;
    }

    private static bool OldLocationCanBeChecked(string folder)
    {
        // A missing parent, inaccessible directory or redirect may represent an offline volume.
        // Require an accessible, plain parent before treating absence as a relink candidate.
        try
        {
            var parent = Directory.GetParent(folder);
            if (parent == null) return false;
            for (var dir = parent; dir != null; dir = dir.Parent)
                if ((File.GetAttributes(dir.FullName) & FileAttributes.ReparsePoint) != 0) return false;
            using var contents = parent.EnumerateFileSystemInfos().GetEnumerator();
            _ = contents.MoveNext();
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
    }
}

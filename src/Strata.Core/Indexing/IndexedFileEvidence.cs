using CORE.Library;

namespace CORE.Indexing;

public sealed record IndexedFileEvidence(string Path, string Status, string[] Reasons);

// Join only observations in the supplied snapshot. A path match does not establish copy identity.
internal sealed class IndexedFileEvidenceLookup
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly Dictionary<string, IndexEntry> executables;
    private readonly ILookup<string, IndexEntry> links;
    private readonly ILookup<string, IndexEntry> conflicts;
    private readonly HashSet<string> blocked;

    internal IndexedFileEvidenceLookup(PathIndexDocument index)
    {
        executables = index.Entries.Where(e => !e.IsDirectory && e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(e => e.Path, Paths);
        links = index.Entries.Where(e => e.Metadata?.ShortcutTarget != null)
            .ToLookup(e => e.Metadata!.ShortcutTarget!, Paths);
        conflicts = index.Entries.Where(e => e.Metadata?.Conflict != null)
            .SelectMany(e => new[] { (Path: e.Metadata!.Conflict!.LinkInfoPath, Entry: e),
                (Path: e.Metadata.Conflict.RelativePathCandidate, Entry: e) })
            .ToLookup(c => c.Path, c => c.Entry, Paths);
        blocked = index.Issues.Select(i => i.Path).Concat(index.Entries.Where(e => e.Stale && e.IsDirectory)
            .Select(e => e.Path)).ToHashSet(Paths);
    }

    private bool Current(IndexEntry entry)
    {
        if (entry.Stale) return false;
        if (blocked.Count == 0) return true;
        for (string? p = entry.Path; p != null; p = Path.GetDirectoryName(p))
            if (blocked.Contains(p)) return false;
        return true;
    }

    internal ExecutableMetadata? CurrentPe(string path) =>
        executables.TryGetValue(path, out var entry) && Current(entry) &&
        entry.Metadata?.Pe is { IsValid: true } pe && IndexMetadata.Valid(entry.Path, entry.Metadata)
            ? pe : null;

    // A conflicting, stale, unavailable or malformed link cannot corroborate a path.
    // Link names and locations do not establish product identity.
    internal bool HasShortcuts => links.Count != 0;

    internal string[] CurrentShortcuts(string path)
    {
        if (!executables.TryGetValue(path, out var executable) || !Current(executable)) return [];
        return links[path].Where(link => !link.IsDirectory && Current(link) &&
                link.Metadata is { Conflict: null, Issue: null, Pe: null } metadata &&
                IndexMetadata.Valid(link.Path, metadata))
            .Select(link => link.Path).OrderBy(p => p, Paths).ThenBy(p => p, StringComparer.Ordinal).ToArray();
    }

    internal IEnumerable<string> ForExecutable(string path, string folderName)
    {
        if (!executables.TryGetValue(path, out var entry)) yield break;
        if (!Current(entry))
        {
            if (entry.Metadata != null || links.Contains(path) || conflicts.Contains(path))
                yield return "Stale or incomplete executable observation.";
            yield break;
        }
        if (entry.Metadata?.Pe is { } pe) yield return pe.Describe(folderName, path);
        if (entry.Metadata?.Issue is { } issue) yield return "Metadata unavailable: " + issue;
        foreach (var link in links[path].OrderBy(e => e.Path, Paths))
            yield return Current(link) ? "Shortcut references this path: " + link.Path :
                "Stale or incomplete shortcut observation: " + link.Path;
        foreach (var link in conflicts[path].OrderBy(e => e.Path, Paths))
            yield return Current(link) ? "Conflicting shortcut candidate (unresolved): " + link.Path :
                "Stale or incomplete shortcut observation: " + link.Path;
    }

    private string TargetStatus(string path) => !executables.TryGetValue(path, out var exe)
        ? "TargetNotIndexed" : !Current(exe) ? "TargetStaleOrIncomplete" : "IndexedPathMatch";

    internal IndexedFileEvidence Describe(IndexEntry entry)
    {
        var current = Current(entry);
        if (entry.Metadata?.Conflict is { } conflict)
            return new(entry.Path, current ? "ShortcutConflict" : "StaleOrIncomplete",
                [$"Unresolved LinkInfo candidate ({TargetStatus(conflict.LinkInfoPath)}): {conflict.LinkInfoPath}",
                 $"Unresolved relative candidate ({TargetStatus(conflict.RelativePathCandidate)}): {conflict.RelativePathCandidate}"]);
        if (entry.Metadata?.ShortcutTarget is { } target)
        {
            var state = !current ? "StaleOrIncomplete" : TargetStatus(target);
            return new(entry.Path, state, ["Recorded shortcut target: " + target]);
        }
        var status = !current ? "StaleOrIncomplete" : entry.Metadata?.Issue ??
            (entry.Metadata == null ? "NotCollected" : "Observed");
        var reasons = entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? ForExecutable(entry.Path, Path.GetFileName(Path.GetDirectoryName(entry.Path)) ?? "").ToArray()
            : Array.Empty<string>();
        return new(entry.Path, status, reasons);
    }
}

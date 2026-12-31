using CORE.Library;
using CORE.Plugins.Configuration;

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
    private readonly PathIndex.SavedScopeResolver resolver;
    private readonly DateTimeOffset? topologyTime;

    internal IndexedFileEvidenceLookup(PathIndexDocument index, PathIndex.SavedScopeResolver? scopes = null)
    {
        resolver = scopes ?? new(index);
        topologyTime = index.AllVolumes ? index.Topology?.MappingSinceUtc : null;
        blocked = index.Issues.Select(i => i.Path).Concat(index.Entries.Where(e => e.Stale && e.IsDirectory)
            .Select(e => e.Path)).ToHashSet(Paths);
        executables = index.Entries.Where(e => !e.IsDirectory && e.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(e => e.Path, Paths);
        links = index.Entries.Where(e => e.Metadata is { Conflict: null, ShortcutTarget: not null } m &&
                IndexMetadata.Valid(e.Path, m))
            .Select(e => (Entry: e, Path: ResolveTarget(e.Metadata!.ShortcutTarget!)))
            .Where(x => x.Path != null).ToLookup(x => x.Path!, x => x.Entry, Paths);
        conflicts = index.Entries.Where(e => e.Metadata?.Conflict != null && IndexMetadata.Valid(e.Path, e.Metadata))
            .SelectMany(e => new[] { ResolveTarget(e.Metadata!.Conflict!.LinkInfoPath),
                ResolveTarget(e.Metadata.Conflict.RelativePathCandidate) }
                .Where(p => p != null).Distinct(Paths).Select(p => (Path: p!, Entry: e)))
            .ToLookup(c => c.Path, c => c.Entry, Paths);
    }

    internal string ResolveScope(string path, out bool available) =>
        resolver.Resolve(path, out available, blocked.Count == 0 ? null : IsBlocked);

    private string? ResolveTarget(string target) => ResolveTarget(target, out _);

    private string? ResolveTarget(string target, out bool available)
    {
        available = false;
        if (!IndexMetadata.IsLocalExecutable(target)) return null;
        try { return ResolveScope(target, out available); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException)
        { return null; }
    }

    private bool IsBlocked(string path)
    {
        if (blocked.Count == 0) return false;
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            if (blocked.Contains(p)) return true;
        return false;
    }

    private bool Current(IndexEntry entry)
    {
        if (entry.Stale) return false;
        if (topologyTime == null) return !IsBlocked(entry.Path);
        try
        {
            var resolved = ResolveScope(entry.Path, out var available);
            return available && (Paths.Equals(entry.Path, resolved) || entry.LastSeenUtc >= topologyTime);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException)
        { return false; }
    }

    // Both observations must cover the current mapping, even after an idle checkpoint.
    private bool CurrentJoin(IndexEntry link, string rawTarget) =>
        Current(link) && TargetStatus(rawTarget, link) == "IndexedPathMatch";

    internal ExecutableMetadata? CurrentPe(string path) =>
        executables.TryGetValue(path, out var entry) && Current(entry) &&
        entry.Metadata?.Pe is { IsValid: true } pe && IndexMetadata.Valid(entry.Path, entry.Metadata)
            ? pe : null;

    // A conflicting, stale, unavailable or malformed link cannot corroborate a path.
    internal bool HasShortcuts => links.Count != 0;

    internal string[] CurrentShortcuts(string path)
    {
        if (!executables.TryGetValue(path, out var executable) || !Current(executable)) return [];
        return links[path].Where(link => !link.IsDirectory &&
                link.Metadata is { Conflict: null, Issue: null, Pe: null, ShortcutTarget: { } target } metadata &&
                IndexMetadata.Valid(link.Path, metadata) && CurrentJoin(link, target))
            .Select(link => link.Path).OrderBy(p => p, Paths).ThenBy(p => p, StringComparer.Ordinal).ToArray();
    }

    internal IEnumerable<string> ForExecutable(string path, string folderName, PluginSettings? settings = null)
    {
        if (!executables.TryGetValue(path, out var entry)) yield break;
        if (!Current(entry))
        {
            if (entry.Metadata != null || links.Contains(path) || conflicts.Contains(path))
                yield return "Stale or incomplete executable observation.";
            yield break;
        }
        if (entry.Metadata?.Pe is { } pe) yield return pe.Describe(folderName, path, settings);
        if (entry.Metadata?.Issue is { } issue) yield return "Metadata unavailable: " + issue;
        foreach (var link in links[path].OrderBy(e => e.Path, Paths))
            yield return CurrentJoin(link, link.Metadata!.ShortcutTarget!)
                ? "Shortcut references this path: " + link.Path
                : "Stale or incomplete shortcut observation: " + link.Path;
        foreach (var link in conflicts[path].OrderBy(e => e.Path, Paths))
            yield return link.Metadata?.Conflict is { } conflict &&
                (Paths.Equals(ResolveTarget(conflict.LinkInfoPath), path) && CurrentJoin(link, conflict.LinkInfoPath) ||
                 Paths.Equals(ResolveTarget(conflict.RelativePathCandidate), path) && CurrentJoin(link, conflict.RelativePathCandidate))
                ? "Conflicting shortcut candidate (unresolved): " + link.Path :
                "Stale or incomplete shortcut observation: " + link.Path;
    }

    private string TargetStatus(string raw, IndexEntry link)
    {
        var path = ResolveTarget(raw, out var available);
        if (path == null) return "InvalidTarget";
        if (!available) return "TargetStaleOrIncomplete";
        return !executables.TryGetValue(path, out var exe) ? "TargetNotIndexed" :
            !Current(exe) || !Paths.Equals(raw, path) && topologyTime != null &&
                (link.LastSeenUtc < topologyTime || exe.LastSeenUtc < topologyTime)
                ? "TargetStaleOrIncomplete" : "IndexedPathMatch";
    }

    private string DescribeTarget(string label, string raw)
    {
        var resolved = ResolveTarget(raw);
        return label + raw + (resolved != null && !Paths.Equals(raw, resolved) ? " (resolved: " + resolved + ")" : "");
    }

    internal IndexedFileEvidence Describe(IndexEntry entry)
    {
        var current = Current(entry);
        if (entry.Metadata?.Conflict is { } conflict)
            return new(entry.Path, current ? "ShortcutConflict" : "StaleOrIncomplete",
                [$"{DescribeTarget("Unresolved LinkInfo candidate: ", conflict.LinkInfoPath)} ({TargetStatus(conflict.LinkInfoPath, entry)})",
                 $"{DescribeTarget("Unresolved relative candidate: ", conflict.RelativePathCandidate)} ({TargetStatus(conflict.RelativePathCandidate, entry)})"]);
        if (entry.Metadata?.ShortcutTarget is { } target)
        {
            var state = !current || !IndexMetadata.Valid(entry.Path, entry.Metadata)
                ? "StaleOrIncomplete" : TargetStatus(target, entry);
            return new(entry.Path, state, [DescribeTarget("Recorded shortcut target: ", target)]);
        }
        var status = !current ? "StaleOrIncomplete" : entry.Metadata?.Issue
            ?? (entry.Metadata != null ? "Observed" : entry.MissingMetadata == MetadataAbsence.Unknown
                ? "NotCollected" : entry.MissingMetadata.ToString());
        var reasons = entry.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? ForExecutable(entry.Path, Path.GetFileName(Path.GetDirectoryName(entry.Path)) ?? "").ToArray()
            : Array.Empty<string>();
        return new(entry.Path, status, reasons);
    }
}

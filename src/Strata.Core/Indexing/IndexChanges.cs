using System.Text.Json;
using System.Text.Json.Serialization;

namespace CORE.Indexing;

public enum IndexChangeKind { Create, Modify, Delete, Move, Offline }
public sealed record IndexChange([property: JsonRequired] IndexChangeKind Kind,
    [property: JsonRequired] string Path, IndexNode? Node = null, string? Destination = null,
    bool? EmptyDirectory = null);

public static partial class PathIndex
{
    private static readonly JsonSerializerOptions EventJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter<IndexChangeKind>(JsonNamingPolicy.CamelCase, false) }
    };

    /// <summary>Apply a complete batch to a saved view. Invalid batches leave the input unchanged.</summary>
    public static PathIndexDocument Apply(PathIndexDocument index, IEnumerable<IndexChange> changes,
        DateTimeOffset? now = null)
    {
        Validate(index);
        ArgumentNullException.ThrowIfNull(changes);
        var timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (timestamp < index.RefreshedUtc) throw new ArgumentException("Change time precedes the index.");
        var entries = index.Entries.ToDictionary(e => e.Path, Paths);
        var issues = index.Issues.ToList();
        var issuePaths = issues.Select(i => i.Path).ToHashSet(Paths);
        var batch = changes.ToArray();
        if (batch.Length == 0) throw new ArgumentException("Provide at least one change.");

        bool InScope(string path) => Canonical(path) && index.Roots.Any(root => Within(path, root));
        bool Root(string path) => index.Roots.Contains(path, Paths);
        bool Blocked(string path)
        {
            for (string? p = path; p != null; p = Path.GetDirectoryName(p))
                if (issuePaths.Contains(p) || entries.TryGetValue(p, out var item) && item.Stale) return true;
            return false;
        }
        void RequireParent(string path)
        {
            var parent = Path.GetDirectoryName(path);
            if (parent == null || !entries.TryGetValue(parent, out var entry) || !entry.IsDirectory || Blocked(parent))
                throw new InvalidOperationException("The parent directory is not completely observed.");
        }
        void RequireCompleteTree(string path)
        {
            if (index.Roots.Any(root => Within(root, path)) || Blocked(path) || issues.Any(i => Within(i.Path, path)) ||
                entries.Values.Any(e => e.Stale && Within(e.Path, path)))
                throw new InvalidOperationException("The subtree is incomplete. Refresh explicitly.");
        }
        IndexNode RequireNode(IndexChange change)
        {
            var node = change.Node;
            if (node == null || node.IsRedirect || !Paths.Equals(node.Path, change.Path) ||
                node.IsDirectory && node.SizeBytes != null || node.SizeBytes < 0)
                throw new ArgumentException("Provide a matching, nonredirect node with valid size.");
            return node;
        }
        foreach (var change in batch)
        {
            if (change == null || !InScope(change.Path) || !Enum.IsDefined(change.Kind))
                throw new ArgumentException("Change path is outside the selected roots or invalid.");
            var path = change.Path;
            if (change.Kind != IndexChangeKind.Move && change.Destination != null ||
                change.Kind is not (IndexChangeKind.Create or IndexChangeKind.Modify) && change.Node != null ||
                change.Kind != IndexChangeKind.Create && change.EmptyDirectory != null)
                throw new ArgumentException("Unexpected change fields.");
            // Narrowing a journal entry cannot represent an operation on an ancestor
            // of a selected journal root. Require an explicit refresh instead.
            if (change.Kind is IndexChangeKind.Delete or IndexChangeKind.Move && index.Journal is { } journal)
            {
                bool StrictAncestor(string candidate) => journal.Roots.Any(root =>
                    !Paths.Equals(root, candidate) && Within(root, candidate));
                if (StrictAncestor(path) || change.Kind == IndexChangeKind.Move &&
                    change.Destination is { } target && Canonical(target) && StrictAncestor(target))
                    throw new InvalidOperationException("Changes to ancestors of journal roots require an explicit refresh.");
            }
            if (change.Kind == IndexChangeKind.Offline)
            {
                if (!Root(path) && (!entries.TryGetValue(path, out var dir) || !dir.IsDirectory))
                    throw new InvalidOperationException("Offline requires a known directory or selected root.");
                foreach (var key in entries.Keys.Where(p => Within(p, path)).ToArray())
                    entries[key] = entries[key] with { Stale = true };
                if (!issues.Any(i => Paths.Equals(i.Path, path) && i.Reason == "Offline"))
                    issues.Add(new(path, "Offline"));
                issuePaths.Add(path);
                continue;
            }
            if (Root(path) || Blocked(path))
                throw new InvalidOperationException("Root or incomplete paths require an explicit refresh.");
            switch (change.Kind)
            {
                case IndexChangeKind.Create:
                    var created = RequireNode(change);
                    if (!created.IsDirectory && change.EmptyDirectory != null)
                        throw new ArgumentException("EmptyDirectory applies only to directory creation.");
                    RequireParent(path);
                    if (entries.ContainsKey(path)) throw new InvalidOperationException("Path already exists.");
                    entries.Add(path, new(path, created.IsDirectory, created.LastWriteUtc, timestamp, false, created.SizeBytes)
                    { MissingMetadata = IndexEntry.ListingOutcome(path, created.IsDirectory) });
                    // A directory creation does not establish that its contents were observed.
                    if (created.IsDirectory && change.EmptyDirectory != true)
                    {
                        issues.Add(new(path, "RescanRequired"));
                        issuePaths.Add(path);
                    }
                    break;
                case IndexChangeKind.Modify:
                    var modified = RequireNode(change);
                    if (!entries.TryGetValue(path, out var old) || old.IsDirectory != modified.IsDirectory)
                        throw new InvalidOperationException("Modification requires a known path of the same kind.");
                    entries[path] = old with { LastWriteUtc = modified.LastWriteUtc, LastSeenUtc = timestamp,
                        SizeBytes = modified.SizeBytes, Metadata = null,
                        MissingMetadata = IndexEntry.ListingOutcome(path, old.IsDirectory, old) };
                    break;
                case IndexChangeKind.Delete:
                    if (!entries.TryGetValue(path, out var deleted)) throw new InvalidOperationException("Unknown path.");
                    if (index.Roots.Any(root => Within(root, path)))
                        throw new InvalidOperationException("Cannot delete an ancestor of a selected root.");
                    if (deleted.IsDirectory)
                    {
                        RequireCompleteTree(path);
                        foreach (var key in entries.Keys.Where(p => Within(p, path)).ToArray()) entries.Remove(key);
                    }
                    else entries.Remove(path);
                    break;
                case IndexChangeKind.Move:
                    var destination = change.Destination;
                    var caseRename = destination != null && Paths.Equals(destination, path) &&
                        !string.Equals(destination, path, StringComparison.Ordinal);
                    if (destination == null || !InScope(destination) || Root(destination) ||
                        Within(destination, path) && !caseRename || Blocked(destination) ||
                        !entries.TryGetValue(path, out var moved) || index.Roots.Any(root => Within(root, path)))
                        throw new InvalidOperationException("Invalid move destination or source.");
                    if (moved.IsDirectory) RequireCompleteTree(path);
                    RequireParent(destination);
                    var moving = moved.IsDirectory ? entries.Values.Where(e => Within(e.Path, path)).ToArray() : [moved];
                    // A relative shortcut can resolve differently after a move. Re-observe before reuse.
                    var rebased = moving.Select(e => e.WithoutMetadata(destination + e.Path[path.Length..])).ToArray();
                    var movingPaths = moving.Select(e => e.Path).ToHashSet(Paths);
                    if (rebased.Any(e => entries.ContainsKey(e.Path) && !movingPaths.Contains(e.Path)) ||
                        rebased.Select(e => e.Path).Distinct(Paths).Count() != rebased.Length)
                        throw new InvalidOperationException("Move would overwrite an indexed path.");
                    foreach (var entry in moving) entries.Remove(entry.Path);
                    foreach (var entry in rebased) entries.Add(entry.Path, entry);
                    entries[destination] = entries[destination] with { LastSeenUtc = timestamp };
                    break;
                default: throw new ArgumentException("Unsupported change.");
            }
        }
        var result = index with { Entries = entries.Values.OrderBy(e => e.Path, Paths).ToArray(),
            Issues = issues.OrderBy(i => i.Path, Paths).ThenBy(i => i.Reason, StringComparer.Ordinal).ToArray(),
            Journal = AppendJournal(index.Journal, batch, timestamp), RefreshedUtc = timestamp };
        Validate(result);
        return result;
    }

    /// <summary>Read an explicitly selected batch and atomically update the selected index.</summary>
    public static PathIndexDocument ApplyFile(string indexPath, string eventsPath)
    {
        indexPath = Full(indexPath);
        var events = ReadChanges(indexPath, eventsPath);
        var index = OpenForUpdate(indexPath, out var original);
        var result = Apply(index, events);
        return SaveCore(indexPath, result, original, true, index);
    }

    /// <summary>Apply a batch without loading the complete index.</summary>
    public static IndexUpdateSummary ApplyFileSummary(string indexPath, string eventsPath)
    {
        indexPath = Full(indexPath);
        return ApplyDatabase(indexPath, ReadChanges(indexPath, eventsPath));
    }

    private static IndexChange[] ReadChanges(string indexPath, string eventsPath)
    {
        eventsPath = Full(eventsPath);
        if (Paths.Equals(indexPath, eventsPath)) throw new ArgumentException("Select a separate events file.");
        EnsurePlainParent(indexPath);
        EnsurePlainFile(indexPath);
        EnsurePlainParent(eventsPath);
        EnsurePlainFile(eventsPath);
        try
        {
            return JsonSerializer.Deserialize<IndexChange[]>(File.ReadAllBytes(eventsPath), EventJson)
                ?? throw new InvalidDataException("Missing index changes.");
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid index changes JSON.", ex); }
    }
}

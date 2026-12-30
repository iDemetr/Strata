namespace CORE.Indexing;

public sealed record IndexJournalEntry(DateTimeOffset OccurredUtc, IndexChangeKind Kind,
    string? Path, string? Destination);
public sealed record IndexJournalState(string[] Roots, TimeSpan Retention, IndexJournalEntry[] Entries);

public static partial class PathIndex
{
    /// <summary>Enable a selective journal for imported changes. Existing entries are narrowed to the new scope.</summary>
    public static PathIndexDocument ConfigureJournal(PathIndexDocument index, IEnumerable<string> roots,
        TimeSpan retention, DateTimeOffset? now = null)
    {
        Validate(index);
        ArgumentNullException.ThrowIfNull(roots);
        var timestamp = JournalTime(index, now);
        var selected = roots.Select(Full).Distinct(Paths).Order(Paths).ToArray();
        if (selected.Length == 0 || selected.Any(p => !index.Roots.Any(root => Within(p, root))) ||
            retention <= TimeSpan.Zero)
            throw new ArgumentException("Select indexed roots and a positive retention.");
        var state = new IndexJournalState(selected, retention, []);
        if (index.Journal != null)
        {
            var prior = Pruned(index.Journal, timestamp)!;
            state = state with { Entries = prior.Entries.Select(e => Narrow(e, selected))
                .OfType<IndexJournalEntry>().ToArray() };
        }
        return index with { Journal = Pruned(state, timestamp) };
    }

    /// <summary>Explicitly remove the journal configuration and its records.</summary>
    public static PathIndexDocument DisableJournal(PathIndexDocument index, DateTimeOffset? now = null)
    {
        Validate(index);
        _ = JournalTime(index, now);
        return index with { Journal = null };
    }

    public static PathIndexDocument PruneJournal(PathIndexDocument index, DateTimeOffset? now = null)
    {
        Validate(index);
        var timestamp = JournalTime(index, now);
        return index with { Journal = Pruned(index.Journal, timestamp) };
    }

    /// <summary>Return only entries still within retention. This does not write the index.</summary>
    public static IndexJournalEntry[] ReadJournal(PathIndexDocument index, DateTimeOffset? now = null)
    {
        Validate(index);
        return Pruned(index.Journal, (now ?? DateTimeOffset.UtcNow).ToUniversalTime())?.Entries ?? [];
    }

    private static DateTimeOffset JournalTime(PathIndexDocument index, DateTimeOffset? now)
    {
        var timestamp = (now ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (timestamp < index.RefreshedUtc) throw new ArgumentException("Journal time precedes the index.");
        return timestamp;
    }

    private static IndexJournalEntry? Narrow(IndexJournalEntry entry, string[] roots)
    {
        bool Selected(string? path) => path != null && roots.Any(root => Within(path, root));
        var path = Selected(entry.Path) ? entry.Path : null;
        var destination = Selected(entry.Destination) ? entry.Destination : null;
        return path == null && destination == null ? null : entry with { Path = path, Destination = destination };
    }

    private static IndexJournalState? Pruned(IndexJournalState? journal, DateTimeOffset now)
    {
        if (journal == null) return null;
        var ticks = Math.Max(DateTimeOffset.MinValue.UtcTicks, now.UtcTicks - journal.Retention.Ticks);
        return journal with { Entries = journal.Entries.Where(e => e.OccurredUtc.UtcTicks > ticks &&
                e.OccurredUtc <= now).ToArray() };
    }

    private static IndexJournalState? AppendJournal(IndexJournalState? journal, IndexChange[] changes, DateTimeOffset now)
    {
        journal = Pruned(journal, now);
        if (journal == null) return null;
        var imported = changes.Select(c => Narrow(new(now, c.Kind, c.Path, c.Destination), journal.Roots))
            .OfType<IndexJournalEntry>();
        return journal with { Entries = journal.Entries.Concat(imported).ToArray() };
    }

    private static void ValidateJournal(PathIndexDocument index)
    {
        var journal = index.Journal;
        if (journal == null) return;
        if (journal.Roots is not { Length: > 0 } || journal.Retention <= TimeSpan.Zero ||
            journal.Entries == null ||
            journal.Roots.Any(r => !Canonical(r) || !index.Roots.Any(root => Within(r, root))) ||
            journal.Roots.Distinct(Paths).Count() != journal.Roots.Length)
            throw new InvalidDataException("Invalid journal configuration.");
        bool ValidSide(string? p) => p == null || Canonical(p) && journal.Roots.Any(root => Within(p, root));
        if (journal.Entries.Any(e => e == null || e.OccurredUtc == default || e.OccurredUtc > index.RefreshedUtc || !Enum.IsDefined(e.Kind) ||
            !ValidSide(e.Path) || !ValidSide(e.Destination) || e.Path == null && e.Destination == null ||
            e.Kind != IndexChangeKind.Move && (e.Path == null || e.Destination != null)))
            throw new InvalidDataException("Invalid journal entry.");
    }

    private static PathIndexDocument ChangeJournalFile(string path, Func<PathIndexDocument, PathIndexDocument> change)
    {
        path = Full(path);
        EnsurePlainParent(path);
        EnsurePlainFile(path);
        var original = File.ReadAllBytes(path);
        var result = change(Decode(original));
        SaveCore(path, result, original, true);
        return result;
    }

    public static PathIndexDocument ConfigureJournalFile(string path, IEnumerable<string> roots, TimeSpan retention) =>
        ChangeJournalFile(path, index => ConfigureJournal(index, roots, retention));
    public static PathIndexDocument DisableJournalFile(string path) => ChangeJournalFile(path, index => DisableJournal(index));
    public static PathIndexDocument PruneJournalFile(string path) => ChangeJournalFile(path, index => PruneJournal(index));
}

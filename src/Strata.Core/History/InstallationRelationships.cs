using System.Text.Json.Serialization;

namespace CORE.History;

[JsonConverter(typeof(JsonStringEnumConverter<RelationshipKind>))]
public enum RelationshipKind { Contains = 1, Uses, Distributes, ChildOf, PossibleDuplicate }

[JsonConverter(typeof(JsonStringEnumConverter<RelationshipStatus>))]
public enum RelationshipStatus { Observed = 1, Confirmed, Hypothesis, Disputed }

/// <summary>One sourced statement about two catalog copies in a successful snapshot.</summary>
public sealed record InstallationRelationship(Guid FromId, Guid ToId, RelationshipKind Kind,
    string Source, string Evidence, DateTimeOffset ObservedUtc, RelationshipStatus Status, int SnapshotNumber)
{
    [JsonIgnore]
    public bool IsContested { get; init; }
}

public static partial class CollectionHistory
{
    internal sealed partial record HistoryFile
    {
        public List<InstallationRelationship> Relationships { get; init; } = [];
    }

    // Both the selected hash and the absence of redirects in the path were
    // checked in the catalog transaction. Never infer edges by replaying paths.
    private static void ObserveRelationships(HistoryFile history)
    {
        var snapshot = history.Snapshots[^1];
        var current = history.Passports.Where(p => p.InLatestSnapshot && p.CatalogId != null)
            .Select(p => p.Id).ToHashSet();
        var copies = (snapshot.Installations ?? [])
            .Where(i => i.CatalogId != null && i.PhysicalPath != null && i.SelectedSha256 != null)
            .Select(i => (Id: Guid.ParseExact(i.CatalogId!, "N"), Path: i.PhysicalPath!, Hash: i.SelectedSha256!))
            .Where(c => current.Contains(c.Id)).OrderBy(c => c.Id).ToArray();
        var byPath = copies.ToLookup(c => c.Path, Paths);
        foreach (var copy in copies)
        {
            for (var path = Path.GetDirectoryName(copy.Path); path != null; path = Path.GetDirectoryName(path))
                foreach (var parent in byPath[path])
                    history.Relationships.Add(new(parent.Id, copy.Id, RelationshipKind.Contains,
                        "Verified catalog paths", Path.GetRelativePath(parent.Path, copy.Path),
                        snapshot.CapturedAtUtc, RelationshipStatus.Observed, history.Snapshots.Count));
        }

        foreach (var group in copies.GroupBy(c => c.Hash, Paths))
        {
            var matches = group.ToArray();
            for (var i = 0; i < matches.Length; i++)
                for (var j = i + 1; j < matches.Length; j++)
                    history.Relationships.Add(new(matches[i].Id, matches[j].Id, RelationshipKind.PossibleDuplicate,
                        "Verified catalog executables", "Same selected executable SHA-256",
                        snapshot.CapturedAtUtc, RelationshipStatus.Hypothesis, history.Snapshots.Count));
        }
    }

    /// <summary>Read historical statements without opening any observed paths.</summary>
    public static InstallationRelationship[] Relationships(string historyPath) =>
        Relationships(Read(Path.GetFullPath(historyPath), null, false));

    internal static InstallationRelationship[] Relationships(HistoryFile history)
    {
        var disputed = history.Relationships.Where(r => r.Status == RelationshipStatus.Disputed)
            .Select(r => (r.SnapshotNumber, r.FromId, r.ToId, r.Kind)).ToHashSet();
        return history.Relationships.Select(r => r with
        {
            IsContested = disputed.Contains((r.SnapshotNumber, r.FromId, r.ToId, r.Kind))
        }).ToArray();
    }

    /// <summary>Attach an operator statement to the latest observation only.</summary>
    public static void AddRelationship(string historyPath, Guid fromId, Guid toId, RelationshipKind kind,
        string source, string evidence, bool confirmed, bool disputed = false)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidence);
        if (!Enum.IsDefined(kind) || kind == RelationshipKind.Contains ||
            disputed && kind == RelationshipKind.PossibleDuplicate)
            throw new ArgumentException("Unsupported relationship or dispute.");
        ChangePassports(historyPath, history =>
            RecordRelationship(history, fromId, toId, kind, source.Trim(), evidence.Trim(), disputed));
    }

    internal static void RecordRelationship(HistoryFile history, Guid fromId, Guid toId,
        RelationshipKind kind, string source, string evidence, bool disputed)
    {
        bool Observed(Guid id) => history.Passports.Any(p =>
            p.Id == id && p.InLatestSnapshot && p.CatalogId != null);
        if (fromId == toId || !Observed(fromId) || !Observed(toId))
            throw new InvalidOperationException("Select two distinct confirmed copies in the latest snapshot.");
        var status = kind == RelationshipKind.PossibleDuplicate ? RelationshipStatus.Hypothesis :
            disputed ? RelationshipStatus.Disputed : RelationshipStatus.Confirmed;
        history.Relationships.Add(new(fromId, toId, kind, source, evidence, DateTimeOffset.UtcNow,
            status, history.Snapshots.Count));
    }

    internal static void ValidateRelationships(HistoryFile history)
    {
        if (history.Relationships == null || history.Relationships.Any(r => r == null ||
            r.SnapshotNumber < 1 || r.SnapshotNumber > history.Snapshots.Count ||
            r.FromId == r.ToId || r.ObservedUtc == default ||
            string.IsNullOrWhiteSpace(r.Source) || string.IsNullOrWhiteSpace(r.Evidence)))
            throw new InvalidDataException("Invalid relationship evidence.");

        var ids = history.Passports.Where(p => p.CatalogId != null).Select(p => p.Id).ToHashSet();
        foreach (var group in history.Relationships.GroupBy(r => r.SnapshotNumber))
        {
            var snapshot = history.Snapshots[group.Key - 1];
            var copies = (snapshot.Installations ?? []).Where(i => i.CatalogId != null && i.PhysicalPath != null)
                .ToDictionary(i => Guid.ParseExact(i.CatalogId!, "N"));
            foreach (var edge in group)
            {
                if (!ids.Contains(edge.FromId) || !ids.Contains(edge.ToId) ||
                    !copies.TryGetValue(edge.FromId, out var from) || !copies.TryGetValue(edge.ToId, out var to))
                    throw new InvalidDataException("Unknown relationship endpoint in snapshot.");
                var valid = edge.Kind switch
                {
                    RelationshipKind.Contains => edge.Status == RelationshipStatus.Observed &&
                        edge.ObservedUtc == snapshot.CapturedAtUtc &&
                        from.SelectedSha256 != null && to.SelectedSha256 != null &&
                        IsWithin(from.PhysicalPath!, to.PhysicalPath!) &&
                        Paths.Equals(edge.Evidence, Path.GetRelativePath(from.PhysicalPath!, to.PhysicalPath!)),
                    RelationshipKind.PossibleDuplicate => edge.Status == RelationshipStatus.Hypothesis,
                    RelationshipKind.Uses or RelationshipKind.Distributes or RelationshipKind.ChildOf =>
                        edge.Status is RelationshipStatus.Confirmed or RelationshipStatus.Disputed,
                    _ => false
                };
                if (!valid) throw new InvalidDataException("Invalid relationship kind, status or location.");
            }
        }
    }
}

using System.Text.Json;
using CORE.Entities;
using CORE.Library;

namespace CORE.History;

public sealed record PassportComponent(string Path, string Kind, string[] Evidence);
public sealed record PassportAssociation(string Source, string Reference, string Evidence, DateTimeOffset ConfirmedUtc);
public sealed record PassportObservation(DateTimeOffset ObservedUtc, string Path, string? Version,
    PassportComponent[] Components, CatalogFolder[] Folders)
{
    public string? Executable { get; init; }
    public string Source { get; init; } = "";
    public string FolderSource { get; init; } = "";
    public string[] RegisteredEntryPoints { get; init; } = [];
    public string[] Exclusions { get; init; } = [];
}
public sealed record PassportChange(DateTimeOffset ObservedUtc, string Kind, string Previous, string Current);
public sealed record InstallationPassport(Guid Id, string ObservationId, string? CatalogId, string Name,
    DateTimeOffset LastSeenUtc, bool InLatestSnapshot, PassportObservation[] Observations,
    PassportAssociation[] Associations)
{
    public PassportChange[] ConfirmedChanges { get; init; } = [];
    public PassportInstallerEvidence[] InstallerEvidence { get; init; } = [];
    public PassportAddonNameList[] AddonNameLists { get; init; } = [];
}

public static partial class CollectionHistory
{
    internal sealed partial record HistoryFile
    {
        public List<InstallationPassport> Passports { get; init; } = [];
        public List<string> DeletedPassportKeys { get; init; } = [];
    }

    // Called only for the newly completed snapshot. Historical snapshots are never replayed.
    internal static HistoryFile ApplyPassports(HistoryFile history)
    {
        var snapshot = history.Snapshots[^1];
        var passports = history.Passports.Select(p => p with { InLatestSnapshot = false }).ToList();
        var indices = passports.Select((p, index) => (Key: PassportKey(p.CatalogId, p.ObservationId,
            p.Observations[^1].Path), index)).ToDictionary(x => x.Key, x => x.index, Paths);
        foreach (var item in snapshot.Installations ?? [])
        {
            if (item.PhysicalPath == null || item.CatalogId == null &&
                (item.Executables.Length == 0 || item.PassportIdentityAmbiguous)) continue;
            var key = PassportKey(item.CatalogId, item.Id, item.PhysicalPath);
            if (history.DeletedPassportKeys.Contains(key, Paths)) continue;
            var index = indices.GetValueOrDefault(key, -1);
            var observation = new PassportObservation(snapshot.CapturedAtUtc, item.PhysicalPath,
                item.ObservedVersion, item.Components, item.Folders)
            {
                Executable = item.MainExecutable,
                Source = item.CatalogId == null ? "Discovery hypothesis" : "Verified catalog copy",
                FolderSource = item.CatalogId == null ? "" : "Explicit catalog choice",
                RegisteredEntryPoints = item.RegisteredEntryPoints,
                Exclusions = item.Exclusions
            };
            if (index < 0)
            {
                var id = item.CatalogId != null ? Guid.ParseExact(item.CatalogId, "N") : Guid.NewGuid();
                passports.Add(new(id, item.Id, item.CatalogId, item.ProductName, snapshot.CapturedAtUtc,
                    true, [observation], []));
                indices.Add(key, passports.Count - 1);
                continue;
            }
            var current = passports[index];
            var last = current.Observations[^1];
            // Only confirmed catalog identities can carry explicit associations across a move.
            var unchanged = Paths.Equals(last.Path, observation.Path) && last.Version == observation.Version &&
                Paths.Equals(last.Executable, observation.Executable) &&
                last.RegisteredEntryPoints.SequenceEqual(observation.RegisteredEntryPoints, Paths) &&
                last.Exclusions.SequenceEqual(observation.Exclusions, Paths) &&
                JsonSerializer.Serialize(last.Components) == JsonSerializer.Serialize(observation.Components) &&
                JsonSerializer.Serialize(last.Folders) == JsonSerializer.Serialize(observation.Folders);
            var changes = ConfirmedPassportChanges(last, observation, item.CatalogId != null);
            passports[index] = current with
            {
                Name = item.ProductName, LastSeenUtc = snapshot.CapturedAtUtc, InLatestSnapshot = true,
                Observations = unchanged ? current.Observations : [.. current.Observations, observation],
                ConfirmedChanges = [.. current.ConfirmedChanges, .. changes]
            };
        }
        history = history with { Passports = passports };
        ObserveRelationships(history);
        return history;
    }

    internal static string PassportKey(string? catalogId, string observationId, string path) =>
        catalogId == null ? "observation:" + observationId + ":" + path : "catalog:" + catalogId;

    internal static PassportChange[] ConfirmedPassportChanges(PassportObservation last,
        PassportObservation current, bool confirmed)
    {
        if (!confirmed) return [];
        var changes = new List<PassportChange>();
        if (!Paths.Equals(last.Path, current.Path))
            changes.Add(new(current.ObservedUtc, "CatalogPathChanged", last.Path, current.Path));
        if (last.Version != null && current.Version != null && last.Version != current.Version)
            changes.Add(new(current.ObservedUtc, "ObservedVersionChanged", last.Version, current.Version));
        return changes.ToArray();
    }

    private static void ValidatePassports(HistoryFile history)
    {
        if (history.Passports == null || history.DeletedPassportKeys == null ||
            history.DeletedPassportKeys.Any(string.IsNullOrWhiteSpace) ||
            history.DeletedPassportKeys.Distinct(Paths).Count() != history.DeletedPassportKeys.Count ||
            history.Passports.Any(p => p == null || p.Id == Guid.Empty || string.IsNullOrWhiteSpace(p.ObservationId) ||
                string.IsNullOrWhiteSpace(p.Name) || p.LastSeenUtc == default ||
                p.CatalogId != null && (!Guid.TryParseExact(p.CatalogId, "N", out var id) || id != p.Id) ||
                p.Observations is not { Length: > 0 } || p.Associations == null || p.ConfirmedChanges == null ||
                p.AddonNameLists == null || p.AddonNameLists.Any(list => list == null || list.RecordedUtc == default ||
                    list.Names == null || list.Names.Length == 0 || list.Names.Any(n => n == null ||
                        n.Kind is not ("Mod" or "Plugin" or "Extension") || string.IsNullOrWhiteSpace(n.Name) ||
                        n.Sources == null || n.Sources.Length == 0 || n.Sources.Any(string.IsNullOrWhiteSpace))) ||
                p.ConfirmedChanges.Any(c => c == null || c.ObservedUtc == default ||
                    string.IsNullOrWhiteSpace(c.Kind) || string.IsNullOrWhiteSpace(c.Previous) || string.IsNullOrWhiteSpace(c.Current)) ||
                p.CatalogId == null && p.ConfirmedChanges.Length != 0 ||
                p.Observations.Any(o => o == null || o.ObservedUtc == default ||
                    string.IsNullOrWhiteSpace(o.Path) || !Path.IsPathFullyQualified(o.Path) ||
                    o.Components == null || o.Folders == null || o.Exclusions == null ||
                    o.Exclusions.Any(p => string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p)) ||
                    o.RegisteredEntryPoints == null ||
                    o.RegisteredEntryPoints.Any(p => string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p)) ||
                    o.Components.Any(c => c == null || string.IsNullOrWhiteSpace(c.Path) ||
                        string.IsNullOrWhiteSpace(c.Kind) || c.Evidence == null ||
                        c.Evidence.Any(string.IsNullOrWhiteSpace)) ||
                    o.Folders.Any(f => f == null || string.IsNullOrWhiteSpace(f.Path) ||
                        !Path.IsPathFullyQualified(f.Path) || string.IsNullOrWhiteSpace(f.Role))) ||
                p.Associations.Any(a => a == null || a.Source is not ("Shortcut" or "Registry") ||
                    string.IsNullOrWhiteSpace(a.Reference) || string.IsNullOrWhiteSpace(a.Evidence) ||
                    a.ConfirmedUtc == default) || p.CatalogId == null && p.Associations.Length != 0) ||
            history.Passports.Any(p => !ValidInstallerEvidence(p, history.Snapshots)) ||
            HasDuplicateInstallerEvidence(history.Passports) ||
            history.Passports.Select(p => p.Id).Distinct().Count() != history.Passports.Count)
            throw new InvalidDataException("Invalid installation passports.");
    }

    public static InstallationPassport[] ListPassports(string historyPath) =>
        Read(Path.GetFullPath(historyPath), null, false).Passports.ToArray();

    public static InstallationPassport ShowPassport(string historyPath, Guid id) =>
        ListPassports(historyPath).SingleOrDefault(p => p.Id == id) ??
        throw new ArgumentException("Unknown passport ID.");

    public static void SaveAddonNames(string historyPath, Guid id, EntityGraph graph, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        ChangePassports(historyPath, history => RecordAddonNames(history, id, graph));
    }

    internal static void RecordAddonNames(HistoryFile history, Guid id, EntityGraph graph)
    {
        if (!AddonPassport.HostObserved(graph, id))
            throw new InvalidOperationException("The selected host is not currently observed in the index.");
        var names = AddonPassport.CaptureNames(AddonPassport.Project(graph, id));
        if (names.Length == 0) throw new InvalidOperationException("No associated add-on names to retain.");
        var index = history.Passports.FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException("Unknown passport ID.");
        var passport = history.Passports[index];
        if (passport.CatalogId == null || !passport.InLatestSnapshot)
            throw new InvalidOperationException("Retaining names requires a currently observed catalog copy.");
        history.Passports[index] = passport with
        {
            AddonNameLists = [.. passport.AddonNameLists, new(DateTimeOffset.UtcNow, names)]
        };
    }

    public static void AddPassportAssociation(string historyPath, Guid id, string source,
        string reference, string evidence, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        if (source is not ("Shortcut" or "Registry")) throw new ArgumentException("Expected Shortcut or Registry.");
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidence);
        ChangePassports(historyPath, history =>
        {
            var index = history.Passports.FindIndex(p => p.Id == id);
            if (index < 0) throw new ArgumentException("Unknown passport ID.");
            var passport = history.Passports[index];
            if (passport.CatalogId == null || !passport.InLatestSnapshot)
                throw new InvalidOperationException("Association requires a currently observed, confirmed catalog copy.");
            if (passport.Associations.Any(a => a.Source == source && Paths.Equals(a.Reference, reference.Trim())))
                throw new InvalidOperationException("Association already exists.");
            history.Passports[index] = passport with
            {
                Associations = [.. passport.Associations, new(source, reference.Trim(), evidence.Trim(), DateTimeOffset.UtcNow)]
            };
        });
    }

    public static void DeletePassport(string historyPath, Guid id, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        ChangePassports(historyPath, history => RemovePassport(history, id));
    }

    internal static void RemovePassport(HistoryFile history, Guid id)
    {
        var passport = history.Passports.SingleOrDefault(p => p.Id == id)
            ?? throw new ArgumentException("Unknown passport ID.");
        history.Passports.Remove(passport);
        history.Relationships.RemoveAll(r => r.FromId == id || r.ToId == id);
        var key = PassportKey(passport.CatalogId, passport.ObservationId, passport.Observations[^1].Path);
        if (!history.DeletedPassportKeys.Contains(key, Paths)) history.DeletedPassportKeys.Add(key);
    }

    private static void ChangePassports(string historyPath, Action<HistoryFile> change)
    {
        historyPath = Path.GetFullPath(historyPath);
        using var gate = AcquireWriterLock(historyPath);
        var history = Read(historyPath, null, false);
        change(history);
        ValidatePassports(history);
        ValidateRelationships(history);
        Save(historyPath, history, overwrite: true);
    }
}

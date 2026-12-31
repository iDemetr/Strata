using CORE.Plugins.Installations;

namespace CORE.History;

// The report is supplied by the operator. Its structure is checked, but its origin
// is not cryptographically authenticated. It never authorizes ownership or actions.
public sealed record PassportInstallerEvidence(DateTimeOffset ConfirmedUtc, string Source,
    string CatalogExecutable, string CatalogSha256, InstallerTraceReport Report)
{
    public int? AfterSnapshotCount { get; init; }
}

public static partial class CollectionHistory
{
    private static bool HasDuplicateInstallerEvidence(IEnumerable<InstallationPassport> passports,
        InstallerTraceReport? incoming = null)
    {
        var sessions = new HashSet<Guid>();
        var launches = new HashSet<(int ProcessId, DateTimeOffset StartedUtc)>();
        bool Duplicate(InstallerTraceReport report) =>
            (report.SessionId is { } session && !sessions.Add(session)) ||
            !launches.Add((report.Launch.ProcessId, report.Launch.StartedUtc));

        if (incoming != null) Duplicate(incoming);
        return passports.SelectMany(p => p.InstallerEvidence).Any(e => Duplicate(e.Report));
    }

    private static bool ValidInstallerReport(InstallerTraceReport? report, DateTimeOffset cutoff, bool allowLegacyChildren)
    {
        if (report == null || report.SessionId == Guid.Empty || report.Status != "Stopped" || report.Launch == null ||
            report.Launch.ProcessId <= 0 || string.IsNullOrWhiteSpace(report.Launch.Name) ||
            report.Launch.StartedUtc == default || report.ConsentUtc == default ||
            report.Launch.StartedUtc > report.ConsentUtc || report.Gaps == null ||
            report.TraceStartedUtc is not { } traceStart || traceStart < report.ConsentUtc || traceStart > cutoff ||
            report.Gaps.Count != 0 || report.Files == null || report.Files.Count is < 1 or > 100000)
            return false;
        var processes = new Dictionary<int, InstallerTraceProcess>();
        if (!allowLegacyChildren && report.SessionId != null && report.Processes == null)
            return false;
        if (report.Processes is { } tree)
        {
            if (tree.Count is < 1 or > 4096) return false;
            DateTimeOffset? previousStart = null;
            for (var index = 0; index < tree.Count; index++)
            {
                var process = tree[index];
                if (process == null || process.ProcessId <= 0 ||
                    process.StoppedUtc is not { } stopped || stopped < process.StartedUtc || stopped > cutoff ||
                    (previousStart is { } last && process.StartedUtc < last) ||
                    !processes.TryAdd(process.ProcessId, process))
                    return false;
                if (index == 0)
                {
                    if (process.ProcessId != report.Launch.ProcessId || process.ParentProcessId != null ||
                        process.StartedUtc != report.Launch.StartedUtc || stopped < traceStart)
                        return false;
                }
                else if (process.StartedUtc < traceStart || process.ParentProcessId is not { } parentId ||
                    !processes.TryGetValue(parentId, out var parent) || parentId == process.ProcessId ||
                    parent.StoppedUtc < process.StartedUtc)
                    return false;
                previousStart = process.StartedUtc;
            }
        }
        else if (!allowLegacyChildren && report.Files.Any(file => file == null || file.ProcessId != report.Launch.ProcessId))
            return false;
        var previous = traceStart;
        foreach (var file in report.Files)
        {
            if (file == null || file.ProcessId <= 0 || file.Time < previous ||
                string.IsNullOrWhiteSpace(file.Path) || file.Path.Length > 32767 ||
                file.Time > cutoff || file.Operation is not ("Create" or "Write" or "DirectoryCreated" or "Supersede" or "Overwrite"))
                return false;
            if (report.Processes != null &&
                (!processes.TryGetValue(file.ProcessId, out var process) ||
                 file.Time < process.StartedUtc || file.Time > process.StoppedUtc))
                return false;
            previous = file.Time;
        }
        return true;
    }

    private static bool MatchesInstallerSnapshot(IReadOnlyList<Snapshot> snapshots, string catalogId,
        PassportInstallerEvidence evidence)
    {
        bool Matches(Snapshot snapshot) => snapshot.Installations?.Any(item =>
            !item.PassportIdentityAmbiguous && Paths.Equals(item.CatalogId, catalogId) &&
            Paths.Equals(item.MainExecutable, evidence.CatalogExecutable) &&
            Paths.Equals(item.SelectedSha256, evidence.CatalogSha256)) == true;

        // Older attachments did not record a snapshot number. Require the path
        // and hash together on one verified observation of the same copy.
        return evidence.AfterSnapshotCount is { } count
            ? count > 0 && count <= snapshots.Count && Matches(snapshots[count - 1])
            : snapshots.Any(Matches);
    }

    private static bool ValidInstallerEvidence(InstallationPassport passport, IReadOnlyList<Snapshot> snapshots) =>
        passport.InstallerEvidence != null &&
        (passport.CatalogId != null || passport.InstallerEvidence.Length == 0) &&
        passport.InstallerEvidence.All(e => e != null && e.ConfirmedUtc != default &&
            e.Source == "Operator supplied installer trace" &&
            !string.IsNullOrWhiteSpace(e.CatalogExecutable) && Path.IsPathFullyQualified(e.CatalogExecutable) &&
            e.CatalogSha256 is { Length: 64 } && e.CatalogSha256.All(Uri.IsHexDigit) &&
            MatchesInstallerSnapshot(snapshots, passport.CatalogId!, e) &&
            ValidInstallerReport(e.Report, e.ConfirmedUtc, allowLegacyChildren: e.AfterSnapshotCount == null));

    // Only the latest saved, confirmed catalog observation can be explicitly linked.
    // No executable, recorded file, or installer path is opened here.
    public static void AddPassportInstallerEvidence(string historyPath, Guid id,
        InstallerTraceReport report, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        var now = DateTimeOffset.UtcNow;
        if (!ValidInstallerReport(report, now, allowLegacyChildren: false)) throw new ArgumentException("Expected a valid stopped installer report without collection gaps.");
        ChangePassports(historyPath, history =>
        {
            var index = history.Passports.FindIndex(p => p.Id == id);
            if (index < 0) throw new ArgumentException("Unknown passport ID.");
            var passport = history.Passports[index];
            if (passport.CatalogId == null || !passport.InLatestSnapshot)
                throw new InvalidOperationException("Association requires a currently observed, confirmed catalog copy.");
            var latest = history.Snapshots[^1];
            var matches = (latest.Installations ?? []).Where(i => i.CatalogId == passport.CatalogId &&
                !i.PassportIdentityAmbiguous).ToArray();
            if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].MainExecutable) ||
                !Path.IsPathFullyQualified(matches[0].MainExecutable!) ||
                matches[0].SelectedSha256 is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit))
                throw new InvalidOperationException("Current catalog identity could not be verified from the saved snapshot.");
            if (HasDuplicateInstallerEvidence(history.Passports, report))
                throw new InvalidOperationException("Installer session is already associated with a passport.");
            history.Passports[index] = passport with
            {
                InstallerEvidence = [.. passport.InstallerEvidence, new(now, "Operator supplied installer trace",
                    matches[0].MainExecutable!, hash, report) { AfterSnapshotCount = history.Snapshots.Count }]
            };
        });
    }
}

using CORE.Plugins.Installations;

namespace CORE.History;

// The report is supplied by the operator. Its structure is checked, but its origin
// is not cryptographically authenticated. It never authorizes ownership or actions.
public sealed record PassportInstallerEvidence(DateTimeOffset ConfirmedUtc, string Source,
    string CatalogExecutable, string CatalogSha256, InstallerTraceReport Report);

public static partial class CollectionHistory
{
    private static bool ValidInstallerReport(InstallerTraceReport? report)
    {
        if (report == null || report.Status != "Stopped" || report.Launch == null ||
            report.Launch.ProcessId <= 0 || string.IsNullOrWhiteSpace(report.Launch.Name) ||
            report.Launch.StartedUtc == default || report.ConsentUtc == default ||
            report.Launch.StartedUtc > report.ConsentUtc || report.Gaps == null ||
            report.TraceStartedUtc is not { } traceStart || traceStart < report.ConsentUtc ||
            report.Gaps.Count != 0 || report.Files == null || report.Files.Count is < 1 or > 100000)
            return false;
        var previous = traceStart;
        foreach (var file in report.Files)
        {
            if (file == null || file.ProcessId <= 0 || file.Time < previous ||
                string.IsNullOrWhiteSpace(file.Path) || file.Path.Length > 32767 ||
                file.Operation is not ("Create" or "Write" or "DirectoryCreated"))
                return false;
            previous = file.Time;
        }
        return true;
    }

    private static bool ValidInstallerEvidence(InstallationPassport passport) =>
        passport.InstallerEvidence != null &&
        (passport.CatalogId != null || passport.InstallerEvidence.Length == 0) &&
        passport.InstallerEvidence.All(e => e != null && e.ConfirmedUtc != default &&
            e.Source == "Operator supplied installer trace" &&
            !string.IsNullOrWhiteSpace(e.CatalogExecutable) && Path.IsPathFullyQualified(e.CatalogExecutable) &&
            e.CatalogSha256 is { Length: 64 } && e.CatalogSha256.All(Uri.IsHexDigit) &&
            ValidInstallerReport(e.Report) && e.ConfirmedUtc >= e.Report.ConsentUtc &&
            e.Report.Files.All(f => f.Time <= e.ConfirmedUtc));

    // Only the latest saved, confirmed catalog observation can be explicitly linked.
    // No executable, recorded file, or installer path is opened here.
    public static void AddPassportInstallerEvidence(string historyPath, Guid id,
        InstallerTraceReport report, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit confirmation is required.");
        if (!ValidInstallerReport(report)) throw new ArgumentException("Expected a valid stopped installer report without collection gaps.");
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
            var now = DateTimeOffset.UtcNow;
            if (report.ConsentUtc > now || report.Files.Any(f => f.Time > now))
                throw new ArgumentException("Report contains future timestamps.");
            if (history.Passports.SelectMany(p => p.InstallerEvidence).Any(e => e.Report.Launch.ProcessId == report.Launch.ProcessId &&
                e.Report.Launch.StartedUtc == report.Launch.StartedUtc && e.Report.ConsentUtc == report.ConsentUtc))
                throw new InvalidOperationException("Installer session is already associated with a passport.");
            history.Passports[index] = passport with
            {
                InstallerEvidence = [.. passport.InstallerEvidence, new(now, "Operator supplied installer trace",
                    matches[0].MainExecutable!, hash, report)]
            };
        });
    }
}

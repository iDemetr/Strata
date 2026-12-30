using System.Text.Json;
using CORE.History;
using CORE.Plugins.Installations;

internal static class PassportCommands
{
    private const int MaxInstallerReportChars = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions InstallerReportOptions = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal const string Help = """
      passport list <history>
      passport show <history> <id>
      passport relate <history> <from-id> <to-id> <Uses|Distributes|ChildOf|PossibleDuplicate> <source> <evidence> [--disputed] --confirm
      passport add <history> <id> <shortcut|registry> <reference> <evidence> --confirm
      passport installer <history> <id> --confirm < report.json
      passport installer <history> <id> --session <guid> --confirm < reports.jsonl
      passport delete <history> <id> --confirm
    """;

    public static bool Run(string[] args) => Run(args, Console.In);

    internal static bool Run(string[] args, TextReader input)
    {
        if (args.Length == 0 || args[0] != "passport") return false;
        switch (args)
        {
            case ["passport", "list", var history]:
                foreach (var p in CollectionHistory.ListPassports(history))
                    Console.WriteLine($"{p.Id} | {p.Name} | {(p.CatalogId == null ? "Tentative" : "Confirmed copy")} | " +
                        $"{(p.InLatestSnapshot ? "Observed" : "Not observed")} | {p.LastSeenUtc:O}");
                break;
            case ["passport", "show", var history, var id]:
                var passport = CollectionHistory.ShowPassport(history, ParseId(id));
                Console.WriteLine(JsonSerializer.Serialize(passport, new JsonSerializerOptions { WriteIndented = true }));
                foreach (var row in CollectionHistory.Relationships(history)
                             .Where(r => r.FromId == passport.Id || r.ToId == passport.Id))
                    HistoryCommands.PrintRelationship(Console.Out, row);
                foreach (var evidence in CollectionHistory.UninstallEvidence(history)
                             .Where(e => string.Equals(e.InstallationId, passport.ObservationId, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"Historical external uninstall evidence | {evidence.OccurredUtc:O} | {evidence.Source}");
                break;
            case ["passport", "relate", var history, var fromId, var toId, var relation, var source, var evidence, .. var flags]:
                if (flags is not (["--confirm"] or ["--disputed", "--confirm"]) ||
                    !Enum.GetNames<RelationshipKind>().Contains(relation, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException(Help);
                CollectionHistory.AddRelationship(history, ParseId(fromId), ParseId(toId),
                    Enum.Parse<RelationshipKind>(relation, true), source, evidence, confirmed: true, disputed: flags.Length == 2);
                Console.WriteLine("Relationship evidence recorded.");
                break;
            case ["passport", "add", var history, var id, var source, var reference, var evidence, "--confirm"]:
                var kind = source switch
                {
                    "shortcut" => "Shortcut",
                    "registry" => "Registry",
                    _ => throw new ArgumentException("Expected shortcut or registry.")
                };
                CollectionHistory.AddPassportAssociation(history, ParseId(id), kind, reference, evidence, confirmed: true);
                Console.WriteLine("Association recorded.");
                break;
            case ["passport", "installer", var history, var id, "--confirm"]:
                var passportId = ParseId(id);
                var report = ReadInstallerReport(input);
                CollectionHistory.AddPassportInstallerEvidence(history, passportId, report, confirmed: true);
                Console.WriteLine("Operator supplied installer evidence recorded.");
                break;
            case ["passport", "installer", var history, var id, "--session", var session, "--confirm"]:
                if (!Guid.TryParse(session, out var sessionId) || sessionId == Guid.Empty)
                    throw new ArgumentException("Expected a nonempty installer session ID.");
                var selectedPassportId = ParseId(id);
                var selected = ReadInstallerSession(input, sessionId);
                CollectionHistory.AddPassportInstallerEvidence(history, selectedPassportId, selected, confirmed: true);
                Console.WriteLine("Operator supplied installer evidence recorded.");
                break;
            case ["passport", "delete", var history, var id, "--confirm"]:
                CollectionHistory.DeletePassport(history, ParseId(id), confirmed: true);
                Console.WriteLine("Passport deleted.");
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    private static Guid ParseId(string id) => Guid.TryParse(id, out var guid)
        ? guid : throw new ArgumentException("Invalid passport ID.");

    private static InstallerTraceReport ReadInstallerReport(TextReader input)
    {
        var buffer = new char[8192];
        var json = new System.Text.StringBuilder();
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (json.Length + count > MaxInstallerReportChars) throw new ArgumentException("Installer report is too large.");
            json.Append(buffer, 0, count);
        }
        return ParseInstallerReport(json.ToString());
    }

    private static InstallerTraceReport ParseInstallerReport(string json) =>
        JsonSerializer.Deserialize<InstallerTraceReport>(json, InstallerReportOptions)
        ?? throw new ArgumentException("Invalid installer report.");

    private static InstallerTraceReport ReadInstallerSession(TextReader input, Guid sessionId)
    {
        const int maxSessions = 4096;
        var buffer = new char[8192];
        var line = new System.Text.StringBuilder();
        var seen = new HashSet<Guid>();
        InstallerTraceReport? selected = null;
        void ConsumeLine()
        {
            if (line.Length > 0 && line[^1] == '\r') line.Length--;
            if (line.Length > MaxInstallerReportChars) throw new ArgumentException("Installer report is too large.");
            var json = line.ToString();
            line.Clear();
            if (string.IsNullOrWhiteSpace(json)) return;
            var report = ParseInstallerReport(json);
            if (report.SessionId is not { } id || id == Guid.Empty)
                throw new ArgumentException("Each installer report must have a nonempty session ID.");
            if (!seen.Add(id)) throw new ArgumentException("Duplicate installer session ID.");
            if (seen.Count > maxSessions) throw new ArgumentException("Too many installer sessions.");
            if (id == sessionId) selected = report;
        }
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            for (var i = 0; i < count; i++)
            {
                var ch = buffer[i];
                if (ch == '\n') ConsumeLine();
                else
                {
                    if (line.Length >= MaxInstallerReportChars + 1) throw new ArgumentException("Installer report is too large.");
                    line.Append(ch);
                }
            }
        }
        ConsumeLine();
        return selected ?? throw new ArgumentException("Installer session ID was not found.");
    }
}

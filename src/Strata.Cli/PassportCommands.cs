using System.Text.Json;
using CORE.History;
using CORE.Plugins.Installations;

internal static class PassportCommands
{
    internal const string Help = """
      passport list <history>
      passport show <history> <id>
      passport relate <history> <from-id> <to-id> <Uses|Distributes|ChildOf|PossibleDuplicate> <source> <evidence> [--disputed] --confirm
      passport add <history> <id> <shortcut|registry> <reference> <evidence> --confirm
      passport installer <history> <id> --confirm < report.json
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
                var report = ReadInstallerReport(input);
                CollectionHistory.AddPassportInstallerEvidence(history, ParseId(id), report, confirmed: true);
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
        const int maxChars = 16 * 1024 * 1024;
        var buffer = new char[8192];
        var json = new System.Text.StringBuilder();
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (json.Length + count > maxChars) throw new ArgumentException("Installer report is too large.");
            json.Append(buffer, 0, count);
        }
        return JsonSerializer.Deserialize<InstallerTraceReport>(json.ToString(), new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false
        }) ?? throw new ArgumentException("Invalid installer report.");
    }
}

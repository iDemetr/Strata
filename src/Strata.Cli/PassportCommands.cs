using System.Text.Json;
using CORE.History;

internal static class PassportCommands
{
    internal const string Help = """
      passport list <history>
      passport show <history> <id>
      passport add <history> <id> <shortcut|registry> <reference> <evidence> --confirm
      passport delete <history> <id> --confirm
    """;

    public static bool Run(string[] args)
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
                foreach (var evidence in CollectionHistory.UninstallEvidence(history)
                             .Where(e => string.Equals(e.InstallationId, passport.ObservationId, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"Historical external uninstall evidence | {evidence.OccurredUtc:O} | {evidence.Source}");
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
}

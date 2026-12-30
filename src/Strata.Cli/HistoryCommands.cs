using System.Globalization;
using CORE.History;

internal static class HistoryCommands
{
    internal const string Help = """
        history owners <folder> <history>
        history installations <history>
        history relationships <history>
        history confirm-uninstall <history> <installation-id> <ISO-8601-date> <source>
        history uninstalls <history>
        """;

    internal static bool Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "history") return false;
        switch (args)
        {
            case ["history", "relationships", var history]:
                foreach (var row in CollectionHistory.Relationships(history))
                    PrintRelationship(Console.Out, row);
                break;
            case ["history", "installations", var history]:
                foreach (var row in CollectionHistory.Installations(history))
                    Console.WriteLine($"{row.Id} | {row.Name} | {row.LastPath} | " +
                        $"{row.FirstSeenUtc:O} | {row.LastSeenUtc:O} | {row.State} | " +
                        $"{(row.IdentityUncertain ? "tentative identity" : "catalog identity")}" +
                        $"{(row.Ambiguous ? " | ambiguous" : "")}");
                break;
            case ["history", "owners", var folder, var history]:
                foreach (var row in CollectionHistory.FolderAssociations(folder, history))
                    Console.WriteLine($"{row.InstallationId} | {row.ProductName} | {row.Role} | " +
                        $"{row.FolderPath} | {row.FirstSeenUtc:O} | {row.LastSeenUtc:O} | " +
                        $"{(row.InLatestSnapshot ? "current" : "historical")} | {row.InstallationPath}");
                break;
            case ["history", "confirm-uninstall", var history, var id, var date, var source]:
                if (!DateTimeOffset.TryParseExact(date, "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var occurred))
                    throw new ArgumentException("Use an ISO-8601 round-trip date with an offset.");
                CollectionHistory.RecordConfirmedUninstall(history, id, occurred, source);
                Console.WriteLine("External uninstall evidence recorded.");
                break;
            case ["history", "uninstalls", var history]:
                foreach (var row in CollectionHistory.UninstallEvidence(history))
                    Console.WriteLine($"{row.InstallationId} | {row.OccurredUtc:O} | {row.Source}");
                break;
            default:
                throw new ArgumentException(Help);
        }
        return true;
    }

    internal static void PrintRelationship(TextWriter output, InstallationRelationship row) =>
        output.WriteLine($"Snapshot {row.SnapshotNumber} | {row.ObservedUtc:O} | {row.FromId} -> {row.ToId} | " +
            $"{row.Kind} | {row.Status}{(row.IsContested ? " (contested)" : "")} | {row.Source} | {row.Evidence}");
}

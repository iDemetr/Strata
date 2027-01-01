using System.Text.Json;
using CORE.History;
using CORE.Plugins.Installations;

internal static class PassportCommands
{
    private static readonly JsonSerializerOptions InstallerReportOptions = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static readonly string Help = $"""
      passport list <history>
      passport show <history> <id>
      {AddonPassportCommands.Help}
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
        if (AddonPassportCommands.Run(args)) return true;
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
        using var stream = new InstallerJsonStream(input, false);
        return ParseInstallerReport(stream);
    }

    private static InstallerTraceReport ParseInstallerReport(Stream stream) =>
        JsonSerializer.Deserialize<InstallerTraceReport>(stream, InstallerReportOptions)
        ?? throw new ArgumentException("Invalid installer report.");

    private static InstallerTraceReport ReadInstallerSession(TextReader input, Guid sessionId)
    {
        const int maxSessions = 4096;
        using var stream = new InstallerJsonStream(input, true);
        var seen = new HashSet<Guid>();
        InstallerTraceReport? selected = null;
        while (stream.NextLine())
        {
            var report = ParseInstallerReport(stream);
            if (report.SessionId is not { } id || id == Guid.Empty)
                throw new ArgumentException("Each installer report must have a nonempty session ID.");
            if (!seen.Add(id)) throw new ArgumentException("Duplicate installer session ID.");
            if (seen.Count > maxSessions) throw new ArgumentException("Too many installer sessions.");
            if (id == sessionId) selected = report;
        }
        return selected ?? throw new ArgumentException("Installer session ID was not found.");
    }

    // Expose one JSON document at a time. Keep unread data after LF for the next
    // session, and preserve split UTF-16 surrogate pairs across TextReader reads.
    private sealed class InstallerJsonStream(TextReader input, bool lineMode) : Stream
    {
        private readonly System.Text.Encoder encoder = new System.Text.UTF8Encoding(false, true).GetEncoder();
        private readonly char[] chars = new char[4096];
        private readonly byte[] bytes = new byte[16384];
        private int start, end, offset, length, characters;
        private bool ended, eof;

        private ReadOnlySpan<char> NextBlock()
        {
            if (start == end)
            {
                start = 0;
                end = input.Read(chars, 0, chars.Length);
                eof = end == 0;
            }
            var block = chars.AsSpan(start, end - start);
            var newline = lineMode ? block.IndexOf('\n') : -1;
            ended = newline >= 0 || eof;
            if (newline >= 0) block = block[..newline];
            start += block.Length + (newline >= 0 ? 1 : 0);
            characters += block.Length;
            // Allow one trailing CR at the limit even when LF arrives in the next block.
            if (characters > InstallerTraceReport.MaxJsonCharacters &&
                !(lineMode && characters == InstallerTraceReport.MaxJsonCharacters + 1 &&
                  (block.IsEmpty || block[^1] == '\r')))
                throw new ArgumentException("Installer report is too large.");
            return block;
        }

        public bool NextLine()
        {
            while (!eof)
            {
                characters = 0;
                var invalidWhitespace = false;
                do
                {
                    var block = NextBlock();
                    if (!block.IsWhiteSpace())
                    {
                        if (invalidWhitespace) throw new JsonException("Invalid whitespace in installer report.");
                        length = encoder.GetBytes(block, bytes, ended);
                        offset = 0;
                        return true;
                    }
                    invalidWhitespace |= block.ContainsAnyExcept(' ', '\t', '\r');
                } while (!ended);
            }
            return false;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> destination)
        {
            if (destination.Length == 0) return 0;
            while (offset == length)
            {
                if (ended) return 0;
                var block = NextBlock();
                length = encoder.GetBytes(block, bytes, ended);
                offset = 0;
            }
            var count = Math.Min(destination.Length, length - offset);
            bytes.AsSpan(offset, count).CopyTo(destination);
            offset += count;
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

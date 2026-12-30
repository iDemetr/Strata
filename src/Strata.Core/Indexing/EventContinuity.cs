using System.Text.Json;
using System.Text.Json.Serialization;

namespace CORE.Indexing;

[JsonConverter(typeof(JsonStringEnumConverter<ContinuityKind>))]
public enum ContinuityKind { Unavailable, Unassessed, Listing, ChangesLost, Monitoring, ChangesCollected }

public sealed record ContinuityObservation(string Scope, string SourceId, DateTimeOffset ObservedUtc,
    [property: JsonRequired] ContinuityKind Kind, IndexNode[]? Entries = null, IndexChange[]? Changes = null,
    DateTimeOffset? SinceUtc = null);
public sealed record ContinuityInput(DateTimeOffset ThroughUtc, ContinuityObservation[] Observations);
public sealed record ContinuityGap(string Scope, DateTimeOffset FromUtc, DateTimeOffset UntilUtc, string Reason);
public sealed record ScopeContinuity(string Scope, string SourceId, string Availability, string Monitoring,
    DateTimeOffset? LastListingUtc, DateTimeOffset? LastCollectedUtc);
public sealed record ContinuityReport(PathIndexDocument Projection, ScopeContinuity[] Scopes,
    ContinuityGap[] Gaps, string HistoryPolicy)
{
    public DateTimeOffset ThroughUtc { get; init; }
    public IndexJournalEntry[] RetainedJournal { get; init; } = [];
}

public static partial class PathIndex
{
    /// <summary>Read only the explicitly selected index and observation file.</summary>
    public static ContinuityReport ReplayContinuityFile(string indexPath, string scope, string observationsPath)
    {
        if (!Canonical(scope)) throw new ArgumentException("Select an absolute canonical directory.");
        indexPath = Full(indexPath);
        observationsPath = Full(observationsPath);
        if (Paths.Equals(indexPath, observationsPath)) throw new ArgumentException("Select a separate observations file.");
        EnsurePlainParent(observationsPath);
        EnsurePlainFile(observationsPath);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
        };
        ContinuityInput input;
        try
        {
            using var stream = File.OpenRead(observationsPath);
            if (stream.Length > 4 * 1024 * 1024) throw new InvalidDataException("Observations exceed the 4 MiB limit.");
            input = JsonSerializer.Deserialize<ContinuityInput>(stream, options)
                ?? throw new InvalidDataException("Missing continuity input.");
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid continuity JSON.", ex); }
        return ReplayContinuity(ScopedDocument(indexPath, scope), scope, input.Observations, input.ThroughUtc);
    }

    /// <summary>Replay a single scope using explicit recursive listings and interval attestations.
    /// Monitoring and collected changes attest complete delivery from SinceUtc through ObservedUtc.
    /// No filesystem access occurs here.</summary>
    public static ContinuityReport ReplayContinuity(PathIndexDocument index, string scope,
        IEnumerable<ContinuityObservation> observations, DateTimeOffset throughUtc)
    {
        Validate(index);
        ArgumentNullException.ThrowIfNull(observations);
        if (!Canonical(scope) || !index.Roots.Any(r => Within(scope, r)) ||
            index.Entries.Any(e => Paths.Equals(e.Path, scope) && !e.IsDirectory) ||
            index.Roots.Any(r => !Paths.Equals(r, scope) && Within(r, scope)) ||
            index.Topology?.Volumes.SelectMany(v => v.Mounts).Any(m => !Paths.Equals(m, scope) && Within(m, scope)) == true ||
            throughUtc == default || throughUtc < index.RefreshedUtc)
            throw new ArgumentException("Invalid scope, boundary or interval.");

        var volume = index.Topology?.Volumes.SelectMany(v => v.Mounts.Select(m => (Volume: v, Mount: m)))
            .Where(x => Within(scope, x.Mount)).OrderByDescending(x => x.Mount.Length).FirstOrDefault().Volume;
        var projection = index;
        var gaps = new List<ContinuityGap>();
        var source = volume?.Identity;
        var cursor = index.RefreshedUtc;
        var eventTime = cursor;
        var availability = "Unknown";
        var monitoring = "NotAssessed";
        DateTimeOffset? listingTime = null, collectedTime = null;
        string? gapReason = null;
        var gapStart = cursor;

        void Stale(string reason)
        {
            projection = projection with
            {
                Entries = projection.Entries.Select(e => Within(e.Path, scope) ? e with { Stale = true } : e).ToArray(),
                Issues = projection.Issues.Where(i => !Within(i.Path, scope))
                    .Append(new(scope, reason)).ToArray()
            };
        }
        void OpenGap(string reason)
        {
            if (gapReason != null)
            {
                if (reason != "ContinuityUnassessed" && reason != gapReason)
                {
                    if (eventTime > gapStart) gaps.Add(new(scope, gapStart, eventTime, gapReason));
                    gapStart = eventTime;
                    gapReason = reason;
                    Stale(reason);
                }
                return;
            }
            gapReason = reason;
            gapStart = cursor;
            Stale(reason);
        }
        void CloseGap(DateTimeOffset at)
        {
            if (gapReason != null && at > gapStart) gaps.Add(new(scope, gapStart, at, gapReason));
            gapReason = null;
        }
        foreach (var o in observations)
        {
            if (o == null || !Paths.Equals(o.Scope, scope) || string.IsNullOrWhiteSpace(o.SourceId) ||
                !Enum.IsDefined(o.Kind) || o.ObservedUtc == default || o.ObservedUtc < eventTime ||
                o.ObservedUtc > throughUtc || source != null && !Paths.Equals(source, o.SourceId))
                throw new ArgumentException("Invalid scope, source or observation time.");
            source ??= o.SourceId;
            eventTime = o.ObservedUtc;
            if (o.Kind != ContinuityKind.Listing && o.Entries != null ||
                o.Kind != ContinuityKind.ChangesCollected && o.Changes != null ||
                o.Kind is not (ContinuityKind.Monitoring or ContinuityKind.ChangesCollected) && o.SinceUtc != null)
                throw new ArgumentException("Unexpected observation fields.");

            if (o.Kind is ContinuityKind.Monitoring or ContinuityKind.ChangesCollected)
            {
                if (o.SinceUtc is not DateTimeOffset since || since < index.RefreshedUtc || since > o.ObservedUtc)
                    throw new ArgumentException("Supply an explicit monitored interval.");
                if (since > cursor && gapReason == null) OpenGap("ContinuityUnassessed");
                if (gapReason != null)
                {
                    if (o.Kind == ContinuityKind.ChangesCollected)
                        throw new InvalidOperationException("Reconcile the scope before applying changes.");
                    monitoring = "Interrupted";
                    continue;
                }
                monitoring = "ContinuousThroughObservation";
                if (o.Kind == ContinuityKind.ChangesCollected)
                {
                    if (availability != "Available" || o.Changes is not { Length: > 0 } ||
                        o.Changes.Any(c => c == null || !Canonical(c.Path) || !Within(c.Path, scope) ||
                            c.Destination != null && (!Canonical(c.Destination) || !Within(c.Destination, scope)) ||
                            c.Kind == IndexChangeKind.Offline || Paths.Equals(c.Path, scope)))
                        throw new InvalidOperationException("Changes require an available listing and scoped paths.");
                    projection = Apply(projection, o.Changes, o.ObservedUtc);
                    collectedTime = o.ObservedUtc;
                }
                cursor = o.ObservedUtc;
                continue;
            }

            // No attestation covers the elapsed interval before this observation.
            if (o.ObservedUtc > cursor && gapReason == null) OpenGap("ContinuityUnassessed");
            switch (o.Kind)
            {
                case ContinuityKind.Unavailable:
                    OpenGap("SourceUnavailable");
                    availability = "Unavailable";
                    monitoring = "Interrupted";
                    break;
                case ContinuityKind.ChangesLost:
                    OpenGap("ChangesLost");
                    monitoring = "Interrupted";
                    break;
                case ContinuityKind.Unassessed:
                    OpenGap("ContinuityUnassessed");
                    monitoring = "NotAssessed";
                    break;
                case ContinuityKind.Listing:
                    var nodes = o.Entries ?? throw new ArgumentException("Provide a complete recursive listing.");
                    if (nodes.Any(n => n == null || !Canonical(n.Path) || !Within(n.Path, scope) ||
                        n.IsRedirect || n.SizeBytes is < 0 || n.IsDirectory && n.SizeBytes != null) ||
                        nodes.Select(n => n.Path).Distinct(Paths).Count() != nodes.Length)
                        throw new ArgumentException("Invalid listing.");
                    var listing = nodes.ToDictionary(n => n.Path, Paths);
                    if (!listing.TryGetValue(scope, out var root) || !root.IsDirectory ||
                        nodes.Any(n => !Paths.Equals(n.Path, scope) &&
                            (Path.GetDirectoryName(n.Path) is not string parent ||
                             !listing.TryGetValue(parent, out var p) || !p.IsDirectory)))
                        throw new ArgumentException("Listing must include its root and all parents.");
                    projection = projection with
                    {
                        Entries = projection.Entries.Where(e => !Within(e.Path, scope))
                            .Concat(nodes.Select(n => new IndexEntry(n.Path, n.IsDirectory, n.LastWriteUtc,
                                o.ObservedUtc, false, n.SizeBytes))).OrderBy(e => e.Path, Paths).ToArray(),
                        Issues = projection.Issues.Where(i => !Within(i.Path, scope)).ToArray(),
                        RefreshedUtc = o.ObservedUtc
                    };
                    CloseGap(o.ObservedUtc);
                    listingTime = o.ObservedUtc;
                    availability = "Available";
                    monitoring = "NotAssessed";
                    cursor = o.ObservedUtc;
                    break;
            }
        }
        if (cursor < throughUtc && gapReason == null) OpenGap("ContinuityUnassessed");
        if (gapReason != null) CloseGap(throughUtc);
        if (monitoring == "ContinuousThroughObservation" && cursor < throughUtc) monitoring = "NotAssessed";

        // A scoped projection cannot retain journal paths outside this scope.
        var retained = ReadJournal(projection, throughUtc).Select(e => Narrow(e, [scope]))
            .OfType<IndexJournalEntry>().ToArray();
        if (projection.Journal is { } journal)
        {
            var roots = journal.Roots.Where(r => Within(r, scope))
                .Concat(journal.Roots.Any(r => Within(scope, r)) ? new[] { scope } : Array.Empty<string>())
                .Distinct(Paths).ToArray();
            projection = projection with { Journal = roots.Length == 0 ? null : journal with { Roots = roots, Entries = retained } };
        }
        Validate(projection);
        return new(projection, [new(scope, source ?? "Unassessed", availability, monitoring, listingTime, collectedTime)],
            gaps.ToArray(), "Application and folder snapshots are retained in the projection. Detailed file changes follow the configured journal scope and retention. Installer tracking requires separate consent per launch.")
        { ThroughUtc = throughUtc, RetainedJournal = retained };
    }
}

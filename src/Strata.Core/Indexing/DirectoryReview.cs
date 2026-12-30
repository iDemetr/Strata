using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Helpers;
using CORE.History;
using CORE.Library;

namespace CORE.Indexing;

/// <summary>Catalog evidence describes a selected scope, not filesystem ownership.</summary>
public sealed record ReviewInstallation(string Id, string Name, string Path)
{
    public bool Confirmed { get; init; }
    public bool Ambiguous { get; init; }
    public string[] Exclusions { get; init; } = [];
}
public sealed record ReviewScope(string InstallationId, string Path, string Kind, string? Role);
public sealed record ReviewMatch(string InstallationId, string Kind, string Scope, string? Role);
public sealed record ReviewDirectory(string Path, bool Stale, string[] Reasons, string[] Evidence, ReviewMatch[] Matches)
{
    public IndexedRecognitionEvidence? Recognition { get; init; }
}
public sealed record ReviewStatistics(int Directories, int Unknown, int Shared, int Ambiguous, int Stale,
    int CoverageIssues, int ExecutableHints);
public sealed record DirectoryReviewDocument(int Version, DateTimeOffset IndexRefreshedUtc, string[] Roots,
    ReviewInstallation[] Installations, ReviewScope[] Scopes, ReviewDirectory[] Directories,
    IndexIssue[] Issues, ReviewStatistics Statistics)
{
    public DateTimeOffset? CatalogCapturedUtc { get; init; }
}

/// <summary>Build a review from saved observations only. No recorded path is opened.</summary>
public static class DirectoryReview
{
    private const int Version = 1;
    private const string Format = "Strata.DirectoryReview";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };
    private sealed record Stored(string Format, DirectoryReviewDocument Review);

    public static DirectoryReviewDocument Build(PathIndexDocument index,
        IEnumerable<InstallationObservation>? catalog = null, DateTimeOffset? catalogCapturedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        var observed = (catalog ?? []).Where(i => i.PhysicalPath != null).ToArray();
        if (observed.Any(i => !Guid.TryParseExact(i.CatalogId ?? i.Id, "N", out var id) || id == Guid.Empty ||
                string.IsNullOrWhiteSpace(i.ProductName) || !Canonical(i.PhysicalPath!) || i.Folders == null ||
                i.Exclusions == null || i.Exclusions.Any(p => !Canonical(p)) ||
                i.Folders.Any(f => !Canonical(f.Path) || string.IsNullOrWhiteSpace(f.Role)) ||
                i.CatalogId == null && i.Folders.Length != 0) ||
            observed.Select(i => i.CatalogId ?? i.Id).Distinct(Paths).Count() != observed.Length)
            throw new InvalidDataException("Invalid catalog observations.");
        var installations = observed.Select(i => new ReviewInstallation(i.CatalogId ?? i.Id, i.ProductName, i.PhysicalPath!)
            { Confirmed = i.CatalogId != null, Ambiguous = i.PassportIdentityAmbiguous, Exclusions = i.Exclusions })
            .OrderBy(i => i.Path, Paths).ThenBy(i => i.Id, Paths).ToArray();
        var scopes = observed.SelectMany(i => new[] { new ReviewScope(i.CatalogId ?? i.Id, i.PhysicalPath!,
                    i.CatalogId == null ? "TentativeInstallationScope" : "InstallationScope", null) }
                .Where(s => !CatalogStore.IsExcluded(i.Exclusions, s.Path))
                .Concat(i.Folders.Where(f => !CatalogStore.IsExcluded(i.Exclusions, f.Path))
                    .Select(f => new ReviewScope(i.CatalogId!, f.Path, "ExplicitFolder", f.Role))))
            .OrderBy(s => s.Path, Paths).ThenBy(s => s.InstallationId, Paths).ToArray();
        var scopesByPath = scopes.ToLookup(s => s.Path, Paths);
        var ownersByName = installations.ToLookup(i => i.Name, Paths);
        var ownersById = installations.ToDictionary(i => i.Id, Paths);
        var issuePaths = index.Issues.Select(i => i.Path).ToHashSet(Paths);
        var issueAncestors = index.Issues.SelectMany(i => Ancestors(i.Path)).ToHashSet(Paths);
        var recognition = IndexedRecognition.Build(index).ToDictionary(r => r.Path, Paths);
        var files = index.Entries.Where(e => !e.IsDirectory).ToLookup(e => Path.GetDirectoryName(e.Path) ?? "", Paths);
        var filesByPath = index.Entries.Where(e => !e.IsDirectory).ToDictionary(e => e.Path, Paths);
        var selectedExecutables = observed.Where(i => i.CatalogId != null)
            .ToLookup(i => i.PhysicalPath!, Paths);
        var indexedDirectories = index.Entries.Where(e => e.IsDirectory).ToArray();
        var indexedPaths = indexedDirectories.Select(e => e.Path).ToHashSet(Paths);
        // An issue can describe an unreadable root or redirect absent from Entries.
        // Keep its location visible without claiming it was observed as a directory.
        var locations = indexedDirectories.Concat(index.Issues.Select(i => i.Path).Concat(scopes.Select(s => s.Path))
            .Concat(recognition.Keys)
            .Where(p => !indexedPaths.Contains(p)).Distinct(Paths)
            .Select(p => new IndexEntry(p, true, null, index.RefreshedUtc, false)));
        var directories = locations.Select(e =>
        {
            bool Excluded(string id) => CatalogStore.IsExcluded(ownersById[id].Exclusions, e.Path);
            var matches = Ancestors(e.Path).SelectMany(p => scopesByPath[p]).Where(s => !Excluded(s.InstallationId)).Select(s => new ReviewMatch(s.InstallationId,
                Paths.Equals(e.Path, s.Path) ? s.Kind : s.Kind == "ExplicitFolder" ? "FolderScope" : s.Kind,
                s.Path, s.Role)).ToList();
            var segments = e.Path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var owner in segments.SelectMany(s => ownersByName[s]).DistinctBy(i => i.Id, Paths).Where(i => !Excluded(i.Id)))
                if (!matches.Any(m => Paths.Equals(m.InstallationId, owner.Id)))
                    matches.Add(new(owner.Id, "NameHint", owner.Path, null));
            var reasons = new List<string>();
            var evidence = new List<string>();
            var explicitOwners = matches.Where(m => m.Kind is "ExplicitFolder" or "FolderScope").Select(m => m.InstallationId).Distinct(Paths).Count();
            var scopedOwners = matches.Where(m => m.Kind is "ExplicitFolder" or "FolderScope")
                .Select(m => m.InstallationId).Distinct(Paths).Count();
            var possibleOwners = matches.Where(m => m.Kind != "NameHint").Select(m => m.InstallationId).Distinct(Paths).Count();
            if (explicitOwners > 1) reasons.Add("Shared");
            else if (possibleOwners > 1 || matches.Any(m => ownersById[m.InstallationId].Ambiguous)) reasons.Add("Ambiguous");
            if (scopedOwners == 0) reasons.Add("Unknown");
            foreach (var m in matches) reasons.Add(m.Kind);
            if (e.Stale) reasons.Add("Stale");
            if (!indexedPaths.Contains(e.Path)) reasons.Add("Unobserved");
            if (!indexedPaths.Contains(e.Path) && scopesByPath.Contains(e.Path)) reasons.Add("ScopeNotIndexed");
            if (issueAncestors.Contains(e.Path) || Ancestors(e.Path).Any(issuePaths.Contains)) reasons.Add("CoverageIssue");
            recognition.TryGetValue(e.Path, out var indexedRecognition);
            if (indexedRecognition != null)
            {
                reasons.Add(indexedRecognition.Classification switch
                {
                    IndexedRecognitionKind.ProductCandidate => "IndexedProductCandidate",
                    IndexedRecognitionKind.PossibleProduct => "IndexedPossibleProduct",
                    IndexedRecognitionKind.Component => "IndexedComponent",
                    _ => "IndexedRecognitionUnresolved"
                });
                if (indexedRecognition.Incomplete) reasons.Add("IndexedRecognitionIncomplete");
                if (indexedRecognition.Stale) reasons.Add("IndexedRecognitionStale");
            }
            foreach (var owner in selectedExecutables[e.Path])
            {
                if (owner.MainExecutable == null || !Canonical(owner.MainExecutable) || !Within(owner.MainExecutable, e.Path))
                {
                    reasons.Add("ExecutableNotRecorded");
                    continue;
                }
                if (!filesByPath.TryGetValue(owner.MainExecutable, out var selected))
                {
                    reasons.Add("ExecutableNotIndexed");
                    evidence.Add(owner.MainExecutable);
                }
                else if (selected.Stale) reasons.Add("StaleEvidence");
            }
            var executables = files[e.Path].Where(f => Path.GetExtension(f.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (executables.Length > 1) reasons.Add("AmbiguousExecutable");
            foreach (var file in executables)
            {
                reasons.Add("ExecutableHint");
                if (file.Stale) reasons.Add("StaleEvidence");
                if (matches.Any(m => m.Kind == "InstallationScope" && !Paths.Equals(m.Scope, e.Path)))
                    reasons.Add("NestedExecutable");
                evidence.Add(file.Path);
            }
            return new ReviewDirectory(e.Path, e.Stale, reasons.Distinct().Order().ToArray(),
                evidence.Order(Paths).ToArray(), matches.OrderBy(m => m.InstallationId, Paths).ThenBy(m => m.Kind).ToArray())
                { Recognition = indexedRecognition };
        }).OrderBy(d => d.Path, Paths).ToArray();
        var stats = new ReviewStatistics(directories.Length, Count("Unknown"), Count("Shared"), Count("Ambiguous"),
            Count("Stale"), Count("CoverageIssue"), Count("ExecutableHint"));
        var review = new DirectoryReviewDocument(Version, index.RefreshedUtc, index.Roots.ToArray(), installations, scopes, directories, index.Issues.ToArray(), stats)
        { CatalogCapturedUtc = catalogCapturedUtc };
        Validate(review);
        return review;
        int Count(string reason) => directories.Count(d => d.Reasons.Contains(reason));
    }

    public static ReviewDirectory[] Query(DirectoryReviewDocument review, string query, string? installationId = null)
        => Query(review, query, installationId, false, null);

    public static ReviewDirectory[] Query(DirectoryReviewDocument review, string query, string? installationId,
        bool unresolvedOnly, string? reason)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(query);
        bool Contains(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool MatchesQuery(ReviewDirectory d) => Contains(d.Path) || d.Reasons.Any(Contains) ||
            d.Evidence.Any(Contains) || d.Recognition is { } r &&
            (Contains(r.Classification.ToString()) || Contains(r.Status) || Contains(r.Uncertainty) ||
             Contains(r.Disposition) || r.Reasons.Any(Contains) ||
             r.Executables.Any(e => Contains(e.Path) || Contains(e.Role.ToString()) || e.Evidence.Any(Contains)));
        return review.Directories.Where(d => MatchesQuery(d) &&
            (installationId == null || d.Matches.Any(m => Paths.Equals(m.InstallationId, installationId))) &&
            (!unresolvedOnly || IsUnresolved(d)) &&
            (reason == null || d.Reasons.Contains(reason, Paths) ||
             d.Recognition?.Reasons.Contains(reason, Paths) == true)).ToArray();
    }

    public static bool IsUnresolved(ReviewDirectory directory) => directory.Reasons.Any(r => r is
        "Unknown" or "NameHint" or "TentativeInstallationScope" or "Shared" or "Ambiguous" or "Stale" or
        "StaleEvidence" or "CoverageIssue" or "Unobserved" or "ScopeNotIndexed" or "ExecutableNotIndexed" or
        "ExecutableNotRecorded" or "NestedExecutable" or "AmbiguousExecutable" or "IndexedPossibleProduct" or
        "IndexedRecognitionUnresolved" or "IndexedRecognitionIncomplete" or "IndexedRecognitionStale");

    private static IEnumerable<string> Ancestors(string path)
    {
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            yield return current;
    }

    public static DirectoryReviewDocument Load(string path)
    {
        path = Path.GetFullPath(path);
        CheckPath(path);
        return Decode(File.ReadAllBytes(path));
    }

    public static void Save(string path, DirectoryReviewDocument review)
    {
        Validate(review);
        path = Path.GetFullPath(path);
        CheckPath(path);
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        byte[]? original = null;
        if (File.Exists(path))
        {
            CheckPath(path);
            original = File.ReadAllBytes(path);
            _ = Decode(original);
        }
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, new Stored(Format, review), Json);
                stream.Flush(true);
            }
            SnapshotCommit.Move(temp, path, original != null, () =>
            {
                CheckPath(path);
                if (original != null && (!File.Exists(path) || !original.AsSpan().SequenceEqual(File.ReadAllBytes(path))))
                    throw new IOException("Review changed during the update.");
            });
            created = false;
        }
        finally { if (created) File.Delete(temp); }
    }

    private static DirectoryReviewDocument Decode(byte[] bytes)
    {
        Stored? stored;
        try { stored = JsonSerializer.Deserialize<Stored>(bytes, Json); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid review JSON.", ex); }
        if (stored?.Format != Format || stored.Review == null) throw new InvalidDataException("Not a Strata directory review.");
        Validate(stored.Review);
        return stored.Review;
    }

    private static void Validate(DirectoryReviewDocument review)
    {
        if (review.Version != Version || review.IndexRefreshedUtc == default || review.Roots is not { Length: > 0 } ||
            review.Roots.Any(r => !Canonical(r)) || review.Installations == null || review.Scopes == null ||
            review.Directories == null || review.Issues == null || review.Statistics == null ||
            review.Installations.Any(i => i == null || !Guid.TryParseExact(i.Id, "N", out _) ||
                string.IsNullOrWhiteSpace(i.Name) || !Canonical(i.Path) || i.Exclusions == null ||
                i.Exclusions.Any(p => !Canonical(p))))
            throw new InvalidDataException("Invalid directory review.");
        var ids = review.Installations.Select(i => i.Id).ToHashSet(Paths);
        var roots = review.Roots.ToHashSet(Paths);
        var scopePaths = review.Scopes.Where(s => s != null).Select(s => s.Path).ToHashSet(Paths);
        bool Covered(string path) => Ancestors(path).Any(roots.Contains);
        if (ids.Count != review.Installations.Length || roots.Count != review.Roots.Length ||
            review.Scopes.Any(s => s == null || !Canonical(s.Path) || !ids.Contains(s.InstallationId) ||
                s.Kind is not ("InstallationScope" or "TentativeInstallationScope" or "ExplicitFolder")) ||
            review.Directories.Any(d => d == null || !Canonical(d.Path) ||
                (!Covered(d.Path) && !scopePaths.Contains(d.Path)) ||
                d.Reasons == null || d.Reasons.Any(string.IsNullOrWhiteSpace) ||
                d.Evidence == null || d.Evidence.Any(string.IsNullOrWhiteSpace) || d.Matches == null ||
                d.Recognition is { } r && (!Paths.Equals(r.Path, d.Path) || !Enum.IsDefined(r.Classification) ||
                    string.IsNullOrWhiteSpace(r.Status) || string.IsNullOrWhiteSpace(r.Uncertainty) ||
                    string.IsNullOrWhiteSpace(r.Disposition) ||
                    r.MainExecutable != null && (!Canonical(r.MainExecutable) ||
                        !Paths.Equals(Path.GetDirectoryName(r.MainExecutable), d.Path)) ||
                    r.Reasons == null || r.Reasons.Any(string.IsNullOrWhiteSpace) ||
                    r.Executables == null || r.Executables.Any(x => x == null ||
                        !Canonical(x.Path) || !Paths.Equals(Path.GetDirectoryName(x.Path), d.Path) ||
                        !Enum.IsDefined(x.Role) || x.Evidence == null || x.Evidence.Any(string.IsNullOrWhiteSpace))) ||
                d.Matches.Any(m => m == null || !Canonical(m.Scope) || !ids.Contains(m.InstallationId))) ||
            review.Directories.Select(d => d.Path).Distinct(Paths).Count() != review.Directories.Length ||
            review.Issues.Any(i => i == null || !Canonical(i.Path) || !Covered(i.Path) || string.IsNullOrWhiteSpace(i.Reason)))
            throw new InvalidDataException("Invalid directory review.");
    }

    private static bool Canonical(string? path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
            Paths.Equals(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))); }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
    }

    private static bool Within(string path, string root) => Paths.Equals(path, root) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    // Only the explicitly selected review file is inspected. Stored roots and
    // association paths are never used as filesystem inputs.
    private static void CheckPath(string path)
    {
        var parent = Directory.GetParent(path) ?? throw new IOException("Select a review file.");
        var ancestors = new Stack<string>();
        for (var dir = parent; dir != null; dir = dir.Parent) ancestors.Push(dir.FullName);
        while (ancestors.TryPop(out var dir))
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Review paths cannot contain redirects.");
        if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Review file cannot be a redirect.");
    }
}

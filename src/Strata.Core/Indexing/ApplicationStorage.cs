using CORE.History;
using CORE.Library;

namespace CORE.Indexing;

public sealed record ApplicationStorageTotals(int Files, long FreshKnownBytes, long StaleKnownBytes,
    int UnknownSizeFiles, int StaleUnknownSizeFiles, int CandidateFiles, long CandidateKnownBytes,
    long StaleCandidateKnownBytes, int CandidateUnknownSizeFiles, int StaleCandidateUnknownSizeFiles);
public sealed record ApplicationStorageRow(string Id, string Name, string? InstallationPath, bool IdentityUncertain,
    bool BindingUncertain, string[] BindingReasons, string[] Scopes, string[] UncoveredScopes, string[] UnverifiedScopes,
    ApplicationStorageTotals Total, ApplicationStorageTotals Shared, IndexIssue[] Issues);
public sealed record ApplicationStorageReport(DateTimeOffset IndexRefreshedUtc, DateTimeOffset HistoryCapturedUtc,
    long? SafeRemovalBytes, ApplicationStorageRow[] Applications);

/// <summary>Logical sizes within observed paths. Overlap is reported per copy and does not prove ownership.</summary>
public static class ApplicationStorage
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private sealed class Totals
    {
        private int files, unknown, staleUnknown, candidates, candidateUnknown, staleCandidateUnknown;
        private long fresh, stale, candidateFresh, candidateStale;
        public void Add(IndexEntry entry, bool candidate)
        {
            checked
            {
                files++;
                if (entry.SizeBytes is { } size)
                {
                    if (entry.Stale) stale += size; else fresh += size;
                }
                else if (entry.Stale) staleUnknown++; else unknown++;
                if (!candidate) return;
                candidates++;
                if (entry.SizeBytes is { } candidateSize)
                {
                    if (entry.Stale) candidateStale += candidateSize; else candidateFresh += candidateSize;
                }
                else if (entry.Stale) staleCandidateUnknown++; else candidateUnknown++;
            }
        }
        public ApplicationStorageTotals Result() => new(files, fresh, stale, unknown, staleUnknown, candidates,
            candidateFresh, candidateStale, candidateUnknown, staleCandidateUnknown);
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p)) yield return p;
    }

    public static ApplicationStorageReport Build(PathIndexDocument index, ReviewObservationSnapshot history)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(history);
        var apps = history.Installations;
        var indexed = index.Entries.ToDictionary(e => e.Path, Paths);
        var bindingReasons = apps.Select(app =>
        {
            var reasons = new List<string>();
            if (index.RefreshedUtc < history.CapturedAtUtc) reasons.Add("IndexPredatesHistory");
            if (app.PhysicalPath == null || !indexed.TryGetValue(app.PhysicalPath, out var dir) ||
                !dir.IsDirectory || dir.Stale) reasons.Add("InstallationScopeUnverified");
            if (app.MainExecutable == null || !indexed.TryGetValue(app.MainExecutable, out var exe) ||
                exe.IsDirectory || exe.Stale) reasons.Add("SelectedExecutableUnverified");
            else
            {
                var evidence = app.Executables.Where(e => Paths.Equals(e.Name, Path.GetFileName(app.MainExecutable))).ToArray();
                if (evidence.Length != 1 || exe.SizeBytes != evidence[0].Length ||
                    exe.LastWriteUtc?.UtcTicks != evidence[0].LastWriteUtcTicks)
                    reasons.Add("ExecutableMetadataUnverified");
            }
            return reasons.ToArray();
        }).ToArray();
        var scopes = apps.Select(app => (app.PhysicalPath == null ? Array.Empty<string>() : new[] { app.PhysicalPath })
            .Concat(app.Folders.Select(f => f.Path)).Where(p => !CatalogStore.IsExcluded(app.Exclusions, p))
            .Distinct(Paths).ToArray()).ToArray();
        var excluded = apps.Select(app => app.Exclusions.ToHashSet(Paths)).ToArray();
        var unverifiedScopes = scopes.Select(paths => paths.Where(path => !indexed.TryGetValue(path, out var entry) ||
            !entry.IsDirectory || entry.Stale).ToArray()).ToArray();
        var owners = new Dictionary<string, HashSet<int>>(Paths);
        var issueOwners = new Dictionary<string, HashSet<int>>(Paths);
        var scopeDescendants = new Dictionary<string, HashSet<int>>(Paths);
        for (var i = 0; i < apps.Length; i++)
        {
            foreach (var scope in scopes[i])
            {
                if (!issueOwners.TryGetValue(scope, out var ids)) issueOwners.Add(scope, ids = []);
                ids.Add(i);
                if (bindingReasons[i].Length == 0 && !unverifiedScopes[i].Contains(scope, Paths))
                {
                    if (!owners.TryGetValue(scope, out var active)) owners.Add(scope, active = []);
                    active.Add(i);
                }
                foreach (var ancestor in Ancestors(scope))
                {
                    if (!scopeDescendants.TryGetValue(ancestor, out var descendants))
                        scopeDescendants.Add(ancestor, descendants = []);
                    descendants.Add(i);
                }
            }
        }
        HashSet<int> Matching(string path)
        {
            var ids = new HashSet<int>();
            var ancestors = Ancestors(path).ToArray();
            foreach (var parent in ancestors)
                if (owners.TryGetValue(parent, out var found)) ids.UnionWith(found);
            ids.RemoveWhere(id => ancestors.Any(excluded[id].Contains));
            return ids;
        }

        var totals = apps.Select(_ => new Totals()).ToArray();
        var shared = apps.Select(_ => new Totals()).ToArray();
        var issues = apps.Select(_ => new Dictionary<string, IndexIssue>(Paths)).ToArray();
        foreach (var entry in index.Entries.Where(e => !e.IsDirectory))
        {
            if (entry.SizeBytes is < 0) throw new InvalidDataException("Negative logical file size.");
            var matches = Matching(entry.Path);
            if (matches.Count == 0) continue;
            var candidate = StorageMap.CandidateKind(entry.Path, Path.GetFileName(entry.Path)) != null;
            foreach (var id in matches)
            {
                totals[id].Add(entry, candidate);
                if (matches.Count > 1) shared[id].Add(entry, candidate);
            }
        }
        foreach (var issue in index.Issues)
        {
            foreach (var ancestor in Ancestors(issue.Path))
                if (issueOwners.TryGetValue(ancestor, out var ids))
                    foreach (var id in ids.Where(id => !Ancestors(issue.Path).Any(excluded[id].Contains)))
                        issues[id][issue.Path] = issue;
            // An inaccessible ancestor also affects a scope beneath it.
            if (scopeDescendants.TryGetValue(issue.Path, out var descendants))
                foreach (var id in descendants.Where(id => !Ancestors(issue.Path).Any(excluded[id].Contains)))
                    issues[id][issue.Path] = issue;
        }
        var rows = apps.Select((app, i) => new ApplicationStorageRow(app.Id, app.ProductName, app.PhysicalPath,
            app.CatalogId == null || app.PassportIdentityAmbiguous || bindingReasons[i].Length != 0,
            bindingReasons[i].Length != 0 || unverifiedScopes[i].Length != 0,
            bindingReasons[i].Concat(unverifiedScopes[i].Length == 0 ? [] : new[] { "ScopeUnverified" }).ToArray(), scopes[i],
            scopes[i].Where(s => !index.Roots.Any(root => Ancestors(s).Contains(root, Paths))).ToArray(),
            unverifiedScopes[i],
            totals[i].Result(), shared[i].Result(), issues[i].Values.OrderBy(v => v.Path, Paths).ToArray()))
            .OrderByDescending(a => a.Total.FreshKnownBytes).ThenBy(a => a.Name, Paths).ToArray();
        return new(index.RefreshedUtc, history.CapturedAtUtc, null, rows);
    }
}

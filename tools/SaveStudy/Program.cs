using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CORE.Entities;
using CORE.Indexing;
using CORE.Modules;

internal sealed record Manifest(string Game, string When, Dictionary<string, long> Files);
internal sealed record RefFile(string Path, long Size, string[] Games);
internal sealed record Finding(string Path, string Role, string[] Roles, string State, long? Size,
    string[] Recommendations, IndexedDataAssociation[] Associations, string[] Sources);
internal sealed record Comparison(string Path, long ReferenceSize, string[] Games, string Scope,
    long? IndexedSize, Finding? Fixed, Finding? Replay);
internal sealed record CoverageMetric(int Full, int Partial, int Zero, double? Macro);
internal sealed record GameCounts(string Game, int Total, int Surfaced, int Save, int Progress, int Recommended);
internal sealed record StudyStats(int Unique, int Surfaced, int Save, int Progress, int Recommended,
    int CandidateAssociations, string SupportedGameAssociations, GameCounts[] Games,
    CoverageMetric SurfacedCoverage, CoverageMetric SaveCoverage, CoverageMetric ProgressCoverage,
    CoverageMetric RecommendedCoverage);

internal static class Program
{
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    static bool Within(string path, string root) => Paths.Equals(path, root) ||
        path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    static void Plain(string path)
    {
        var full = Path.GetFullPath(path);
        var chain = new Stack<string>();
        for (string? p = full; p != null; p = Path.GetDirectoryName(p)) chain.Push(p);
        foreach (var p in chain)
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse point rejected.");
    }

    static string Scalar(string text)
    {
        text = text.Trim();
        if (text.StartsWith('"')) return JsonSerializer.Deserialize<string>(text) ?? throw new InvalidDataException();
        if (text.StartsWith('\'')) {
            if (!text.EndsWith('\'')) throw new InvalidDataException();
            return text[1..^1].Replace("''", "'");
        }
        return text;
    }

    // Deliberately limited to Ludusavi's single-backup mapping layout. Reject unsupported layouts.
    static Manifest Parse(IEnumerable<string> lines)
    {
        string? game = null, when = null, path = null;
        bool files = false, inBackup = false;
        int backups = 0;
        var result = new Dictionary<string, long>(Paths);
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw == "---") continue;
            int indent = raw.Length - raw.TrimStart().Length;
            var line = raw.Trim();
            if (indent == 0) {
                if (path != null) throw new InvalidDataException("Missing reference size.");
                files = false; inBackup = false;
                if (line.StartsWith("name: ")) game = Scalar(line[6..]);
                if (line.StartsWith("children:") && line is not ("children: {}" or "children: []"))
                    throw new InvalidDataException("Child manifests are unsupported.");
                continue;
            }
            if (indent == 2 && line.StartsWith("- name: ")) {
                if (path != null) throw new InvalidDataException("Missing reference size.");
                backups++; inBackup = true; files = false; path = null; continue;
            }
            if (indent == 4 && inBackup) {
                if (path != null) throw new InvalidDataException("Missing reference size.");
                if (line.StartsWith("children:") && line is not ("children: {}" or "children: []"))
                    throw new InvalidDataException("Child manifests are unsupported.");
                files = line == "files:";
                if (line.StartsWith("when: ")) when = Scalar(line[6..]);
                path = null; continue;
            }
            if (!files) continue;
            if (indent == 6) {
                if (path != null) throw new InvalidDataException("Missing reference size.");
                if (!line.EndsWith(':')) throw new InvalidDataException("Invalid file mapping.");
                path = Scalar(line[..^1]).Replace('/', Path.DirectorySeparatorChar);
                if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("Nonabsolute reference.");
                path = Path.GetFullPath(path);
                continue;
            }
            if (indent == 8 && line.StartsWith("size: ")) {
                if (path == null || !long.TryParse(line[6..], out var size) || size < 0 ||
                    !result.TryAdd(path, size)) throw new InvalidDataException("Invalid reference size.");
                path = null;
            }
        }
        if (game == null || backups != 1 || when == null || path != null)
            throw new InvalidDataException("Expected one dated backup.");
        return new(game, when, result);
    }

    static (Manifest[] Manifests, int Missing, int Redirected) Manifests(string root)
    {
        Plain(root);
        var manifests = new List<Manifest>();
        int missing = 0, redirected = 0;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) { redirected++; continue; }
            var file = Path.Combine(dir, "mapping.yaml");
            try { Plain(file); } catch (FileNotFoundException) { missing++; continue; }
            manifests.Add(Parse(File.ReadLines(file)));
        }
        return (manifests.ToArray(), missing, redirected);
    }

    static Finding Convert(GlobalDataFile f) => new(f.Path, f.Role, f.Roles, f.State.ToString(), f.SizeBytes,
        f.Assessments.Select(a => a.Recommendation).Distinct().ToArray(), f.Associations, f.Sources);
    static bool Recommended(Finding? f) => f?.Recommendations.Contains("Review for backup") == true;
    static bool Progress(Finding? f) => f?.Roles.Contains("GameProgress") == true;
    static bool Save(Finding? f) => f?.Roles.Contains("Save") == true;
    static StudyStats Stats(IEnumerable<Comparison> input, Func<Comparison, Finding?> select, Func<Comparison, bool> include)
    {
        var rows = input.Where(include).ToArray();
        var games = rows.SelectMany(r => r.Games.Select(g => (g, r))).GroupBy(x => x.g, Paths)
            .Select(g => new GameCounts(g.Key, g.Count(), g.Count(x => select(x.r) != null),
                g.Count(x => Save(select(x.r))), g.Count(x => Progress(select(x.r))),
                g.Count(x => Recommended(select(x.r)))))
            .OrderBy(g => g.Game, Paths).ToArray();
        // All denominators use unique paths per game; shared paths contribute once per membership.
        CoverageMetric Coverage(Func<GameCounts, int> count) => new(
            games.Count(g => count(g) == g.Total),
            games.Count(g => count(g) > 0 && count(g) < g.Total),
            games.Count(g => count(g) == 0),
            games.Length == 0 ? null : games.Average(g => (double)count(g) / g.Total));
        return new(rows.Length, rows.Count(r => select(r) != null), rows.Count(r => Save(select(r))),
            rows.Count(r => Progress(select(r))), rows.Count(r => Recommended(select(r))),
            rows.Count(r => select(r)?.Associations.Length > 0), "Unknown without independent adjudication", games,
            Coverage(g => g.Surfaced), Coverage(g => g.Save), Coverage(g => g.Progress), Coverage(g => g.Recommended));
    }

    static void WriteRows(string path, IEnumerable<Finding> rows)
    {
        using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
        foreach (var row in rows) writer.WriteLine(JsonSerializer.Serialize(row, Json));
    }

    static int SelfTest()
    {
        var m = Parse("""
---
name: Fiction
backups:
  - name: dummy.zip
    when: "2026-01-01T00:00:00Z"
    files:
      "C:/Fiction/Game/Saves/a.sav":
        hash: dummy
        size: 12
""".Split('\n').Select(x => x.TrimEnd('\r')));
        if (m.Files.Count != 1 || m.Files.Values.Single() != 12) throw new Exception("Parser fixture failed.");
        var entries = new Dictionary<string, IndexEntry>(Paths);
        void Add(string path, long size) {
            entries[path] = new(path, false, null, Epoch, false, size);
            for (var p = Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
                entries.TryAdd(p, new(p, true, null, Epoch, false));
        }
        for (int i = 0; i < 2000; i++) Add($@"C:\Fiction\Game\Saves\{i}.sav", 12);
        Add(@"C:\Fiction\Other\unusual.blob", 5);
        Add(@"C:\Fiction\Game\Cache\temp.cache", 3);
        Add(@"C:\Fiction\Tests\fixtures\sample.sav", 7);
        Add(@"C:\Fiction\Tests\fixtures\fixture.py", 10);
        var doc = new PathIndexDocument(1, [@"C:\Fiction"], entries.Values.ToArray(), [], Epoch);
        var modules = ModuleRegistry.CreateBundled();
        Dictionary<string, Finding> RunOnce() => PathIndex.DiscoverStudyData(doc,
            () => doc.Entries.OrderBy(e => e.Path, Paths), modules).Files.Select(Convert).ToDictionary(f => f.Path, Paths);
        var a = RunOnce();
        var b = RunOnce();
        if (JsonSerializer.Serialize(a.OrderBy(x => x.Key, Paths), Json) != JsonSerializer.Serialize(b.OrderBy(x => x.Key, Paths), Json))
            throw new Exception("Repeatability failed.");
        if (!a.ContainsKey(@"C:\Fiction\Game\Saves\0.sav") || a.ContainsKey(@"C:\Fiction\Other\unusual.blob"))
            throw new Exception("Discovery fixture failed.");
        if (a.TryGetValue(@"C:\Fiction\Game\Cache\temp.cache", out var cache) && Recommended(cache))
            throw new Exception("Cache fixture failed.");
        if (a.TryGetValue(@"C:\Fiction\Tests\fixtures\sample.sav", out var fixture) && Recommended(fixture))
            throw new Exception("Fixture recommendation failed.");
        var comparisons = Enumerable.Range(0, 2000).Select(i => {
            var path = $@"C:\Fiction\Game\Saves\{i}.sav";
            return new Comparison(path, 12, i == 0 ? ["A", "B", "D"] : ["A", "B"],
                "FreshSameSize", 12, a[path], null);
        }).Concat([
            new(@"C:\Fiction\Other\unusual.blob", 5, ["C"], "FreshSameSize", 5, null, null),
            new(@"C:\Fiction\Other\second.blob", 5, ["D"], "FreshSameSize", 5, null, null)
        ]).ToArray();
        var stats = Stats(comparisons, c => c.Fixed, _ => true);
        if (!Within(@"C:\Fiction\x", @"C:\") || stats.Unique != 2002 || stats.Recommended != 2000 ||
            stats.RecommendedCoverage != new CoverageMetric(2, 1, 1, 0.625) ||
            stats.SurfacedCoverage != new CoverageMetric(2, 1, 1, 0.625) ||
            stats.Games.Single(g => g.Game == "D").Total != 2)
            throw new Exception("Comparison fixture failed.");
        Console.WriteLine("SaveStudy in-memory fixtures passed.");
        return 0;
    }

    static int Diff(string before, string after, string output)
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "docs", "reports"));
        string CheckInput(string path) {
            path = Path.GetFullPath(path);
            if (!Within(path, root)) throw new IOException("Report outside workspace.");
            Plain(path);
            return path;
        }
        before = CheckInput(before);
        after = CheckInput(after);
        output = Path.GetFullPath(output);
        if (!Within(output, root)) throw new IOException("Output outside workspace.");
        Plain(Path.GetDirectoryName(output)!);
        using var a = JsonDocument.Parse(File.ReadAllText(before));
        using var b = JsonDocument.Parse(File.ReadAllText(after));
        var x = a.RootElement;
        var y = b.RootElement;
        if (x.GetProperty("schema").GetInt32() != 1 || y.GetProperty("schema").GetInt32() != 1 ||
            x.GetProperty("snapshotRevision").GetString() != y.GetProperty("snapshotRevision").GetString())
            throw new InvalidDataException("Different snapshot.");
        Dictionary<string, Comparison> ReadDetails(JsonElement doc) =>
            doc.GetProperty("details").Deserialize<Comparison[]>(new JsonSerializerOptions {
                PropertyNameCaseInsensitive = true
            })!.ToDictionary(c => c.Path, Paths);
        var old = ReadDetails(x);
        var current = ReadDetails(y);
        if (!old.Keys.ToHashSet(Paths).SetEquals(current.Keys)) throw new InvalidDataException("Different reference paths.");
        var changed = new List<object>();
        static string Signature(Finding? f) => f == null ? "" : JsonSerializer.Serialize(new {
            f.Role, roles = f.Roles.Order(StringComparer.Ordinal), f.State,
            recommendations = f.Recommendations.Order(StringComparer.Ordinal),
            associations = f.Associations.OrderBy(a => a.InstallationId, StringComparer.Ordinal).ThenBy(a => a.Source, StringComparer.Ordinal)
        });
        foreach (var (path, prior) in old) {
            var next = current[path];
            if (prior.Scope != next.Scope || prior.ReferenceSize != next.ReferenceSize ||
                !prior.Games.ToHashSet(Paths).SetEquals(next.Games)) throw new InvalidDataException("Reference changed.");
            if (Signature(prior.Fixed) != Signature(next.Fixed) || Signature(prior.Replay) != Signature(next.Replay))
                changed.Add(new { path, prior.Games, beforeFixed = prior.Fixed, afterFixed = next.Fixed,
                    beforeReplay = prior.Replay, afterReplay = next.Replay });
        }
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, new {
            schema = 1, beforeRevision = x.GetProperty("revision"), afterRevision = y.GetProperty("revision"),
            beforeFixed = x.GetProperty("fixedIndex"), afterFixed = y.GetProperty("fixedIndex"),
            beforeReplay = x.GetProperty("replay"), afterReplay = y.GetProperty("replay"),
            changedCount = changed.Count, changed
        }, Json);
        return 0;
    }

    static int Run(string index, string manifests, string output, string revision)
    {
        var repo = Directory.GetCurrentDirectory();
        var reportRoot = Path.Combine(repo, "docs", "reports");
        Plain(reportRoot);
        output = Path.GetFullPath(output);
        if (!Within(output, reportRoot) || Directory.Exists(output) || File.Exists(output))
            throw new IOException("Output must be a new directory under docs/reports.");
        Plain(Path.GetDirectoryName(output)!);
        Directory.CreateDirectory(output);
        Plain(output);
        var modules = ModuleRegistry.CreateBundled();
        PathIndexDocument? header = null;
        string? snapshotRevision = null;
        Dictionary<string, Finding>? fixedRows = null;
        // Finish and persist unassisted output before opening any reference manifest.
        PathIndex.ReadImmutableStudy(index, (h, read, rev) => {
            header = h;
            snapshotRevision = rev;
            var data = PathIndex.DiscoverStudyData(h, read, modules);
            fixedRows = data.Files.Select(Convert).ToDictionary(f => f.Path, Paths);
            WriteRows(Path.Combine(output, "fixed.ndjson"), fixedRows.Values);
            return true;
        });
        var (refs, missingManifests, redirectedDirectories) = Manifests(manifests);
        var grouped = refs.SelectMany(g => g.Files.Select(f => (g.Game, f.Key, Size: f.Value)))
            .GroupBy(x => x.Key, Paths).Select(g => {
                var sizes = g.Select(x => x.Size).Distinct().ToArray();
                if (sizes.Length != 1) throw new InvalidDataException("Conflicting reference sizes.");
                return new RefFile(g.Key, sizes[0], g.Select(x => x.Game).Distinct(Paths).ToArray());
            }).ToArray();
        var wanted = grouped.Select(r => r.Path).ToHashSet(Paths);
        var observed = new Dictionary<string, IndexEntry>(Paths);
        var blocked = header!.Issues.Select(i => i.Path).ToHashSet(Paths);
        PathIndex.ReadImmutableStudy(index, (h, read, rev) => {
            if (rev != snapshotRevision || h.RefreshedUtc != header.RefreshedUtc) throw new InvalidDataException("Snapshot changed.");
            foreach (var entry in read()) {
                if (wanted.Contains(entry.Path)) observed.Add(entry.Path, entry);
                if (entry.IsDirectory && entry.Stale) blocked.Add(entry.Path);
            }
            return true;
        });
        var replayEntries = new Dictionary<string, IndexEntry>(Paths);
        var roots = new HashSet<string>(Paths);
        foreach (var r in grouped) {
            replayEntries[r.Path] = new(r.Path, false, null, Epoch, false, r.Size);
            for (var p = Path.GetDirectoryName(r.Path); p != null; p = Path.GetDirectoryName(p)) {
                replayEntries.TryAdd(p, new(p, true, null, Epoch, false));
                if (Paths.Equals(p, Path.GetPathRoot(p))) { roots.Add(p); break; }
            }
        }
        var replayDoc = new PathIndexDocument(1, roots.ToArray(), replayEntries.Values.ToArray(), [], Epoch);
        // Use the identical unbounded Core path for the replay.
        var replayRows = PathIndex.DiscoverStudyData(replayDoc, () => replayDoc.Entries.OrderBy(e => e.Path, Paths), modules)
            .Files.Select(Convert).ToDictionary(f => f.Path, Paths);
        var comparisons = grouped.Select(r => {
            observed.TryGetValue(r.Path, out var e);
            fixedRows!.TryGetValue(r.Path, out var f);
            replayRows.TryGetValue(r.Path, out var q);
            bool blockedPath = blocked.Any(p => Within(r.Path, p));
            string scope = blockedPath ? "CoverageGap" : e != null ? e.Stale ? "Stale" : e.SizeBytes == null ? "UnknownSize" :
                e.SizeBytes == r.Size ? "FreshSameSize" : "SizeChanged" :
                !header!.Roots.Any(root => Within(r.Path, root)) ? "OutsideRoots" :
                header.Issues.Any(i => Within(r.Path, i.Path)) ? "CoverageGap" : "NotIndexed";
            return new Comparison(r.Path, r.Size, r.Games, scope, e?.SizeBytes, f, q);
        }).ToArray();
        using var report = new FileStream(Path.Combine(output, "summary.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(report, new {
            schema = 1, revision, snapshotRevision, generatedUtc = DateTimeOffset.UtcNow, settings = "CreateBundled defaults, no catalog, history or selections",
            header!.RefreshedUtc, header.Roots, header.Issues, missingManifests, redirectedDirectories,
            manifests = refs.Select(m => new { m.Game, m.When, files = m.Files.Count }),
            references = grouped.Length, scope = comparisons.GroupBy(c => c.Scope).ToDictionary(g => g.Key, g => g.Count()),
            fixedIndex = Stats(comparisons, c => c.Fixed, c => c.Scope is "FreshSameSize" or "SizeChanged"),
            fixedSameSize = Stats(comparisons, c => c.Fixed, c => c.Scope == "FreshSameSize"),
            replay = Stats(comparisons, c => c.Replay, _ => true),
            changes = comparisons.Select(c => new { c.Path, c.Games, fixedSurfaced = c.Fixed != null,
                replaySurfaced = c.Replay != null, fixedRecommended = Recommended(c.Fixed), replayRecommended = Recommended(c.Replay) }),
            details = comparisons,
            extraProgressCount = fixedRows!.Values.Count(f => Progress(f) && !wanted.Contains(f.Path)),
            extraSaveCount = fixedRows.Values.Count(f => Save(f) && !wanted.Contains(f.Path)),
            extraRecommendationCount = fixedRows.Values.Count(f => Recommended(f) && !wanted.Contains(f.Path)),
            extraReview = fixedRows.Values.Where(f => (Progress(f) || Save(f) || Recommended(f)) && !wanted.Contains(f.Path)).Take(100),
            fullCandidateOutput = "fixed.ndjson",
            limits = "Reference is historical and incomplete. Extras are unreviewed, not false positives. Candidate association is not ownership. Fixed metrics use fresh indexed paths, with equal-size metrics reported separately. Replay uses all reference paths and is not live discovery."
        }, Json);
        return 0;
    }

    static int Main(string[] args)
    {
        try {
            if (args is ["--self-test"]) return SelfTest();
            if (args is ["--diff", var before, var after, var output]) return Diff(before, after, output);
            if (args.Length != 8 || args[0] != "--index" || args[2] != "--manifests" ||
                args[4] != "--output" || args[6] != "--revision") throw new ArgumentException();
            return Run(args[1], args[3], args[5], args[7]);
        } catch (Exception ex) {
            Console.Error.WriteLine("Study failed: " + ex.GetType().Name);
            if (args is ["--self-test"]) Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}

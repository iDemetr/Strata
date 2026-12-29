using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class Program
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };
    private static readonly Regex IdPattern = new(@"^\d{8}T\d{9}Z-[a-f0-9]{8}$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static int Main(string[] args)
    {
        var stage = "arguments";
        try
        {
            if (args.Length != 3 || args[0] != "--before" || args[2] != "--latest" || !IdPattern.IsMatch(args[1]))
                throw new ArgumentException();
            var repo = Directory.GetCurrentDirectory();
            if (!File.Exists(Path.Combine(repo, "Strata.slnx"))) throw new IOException();
            var output = Path.Combine(repo, "docs", "reports");
            ValidateOutput(repo, output);
            var beforeId = args[1];
            EnsureNoRedirect(Path.Combine(output, "latest.html"));
            var pointer = File.ReadLines(Path.Combine(output, "latest.html")).First();
            const string prefix = "<!-- StrataRecognitionReport:v1 run=";
            const string suffix = " -->";
            if (!pointer.StartsWith(prefix, StringComparison.Ordinal) || !pointer.EndsWith(suffix, StringComparison.Ordinal))
                throw new InvalidDataException();
            var afterId = pointer[prefix.Length..^suffix.Length];
            if (!IdPattern.IsMatch(afterId) || beforeId == afterId) throw new InvalidDataException();
            var beforeDir = Path.Combine(output, "runs", beforeId);
            var afterDir = Path.Combine(output, "runs", afterId);
            var assessmentPath = Path.Combine(output, "study", beforeId + "-assessment.json");
            foreach (var path in new[] { Path.Combine(beforeDir, "report.json"), Path.Combine(beforeDir, "topology.jsonl"),
                Path.Combine(afterDir, "report.json"), Path.Combine(afterDir, "topology.jsonl"), assessmentPath })
                EnsureNoRedirect(path);
            stage = "reports";
            var before = Read<Report>(Path.Combine(beforeDir, "report.json"));
            var after = Read<Report>(Path.Combine(afterDir, "report.json"));
            var assessment = Read<AssessmentFile>(assessmentPath);
            if (before.SchemaVersion != 1 || after.SchemaVersion != 1 || assessment.SchemaVersion != 1 ||
                before.RunId != beforeId || after.RunId != afterId || assessment.RunId != beforeId ||
                assessment.Entries.Length == 0 || assessment.Entries.Select(a => a.Rank).Distinct().Count() != assessment.Entries.Length ||
                assessment.Entries.Select(a => a.Path).Distinct(Paths).Count() != assessment.Entries.Length)
                throw new InvalidDataException();
            stage = "independent-review";
            var exeReviewPath = Path.Combine(output, "study", beforeId + "-exe-review-v2.json");

            var exeComparisonPath = Path.Combine(output, "study", beforeId + "-" + afterId + "-exe-comparison.json");
            if (!File.Exists(exeComparisonPath))
                exeComparisonPath = Path.Combine(output, "study", beforeId + "-exe-comparison.json");
            ExeComparison? exeComparison = null;
            ExeReview? exeReview = null;
            EnsureNoRedirect(exeReviewPath);
            EnsureNoRedirect(exeComparisonPath);
            if (File.Exists(exeReviewPath))
            {
                exeReview = Read<ExeReview>(exeReviewPath);
                if (exeReview.SchemaVersion != 2 || exeReview.BeforeRun != beforeId) throw new InvalidDataException();
            }
            if (File.Exists(exeComparisonPath))
            {
                exeComparison = Read<ExeComparison>(exeComparisonPath);
                if (exeComparison.SchemaVersion != 2 || exeComparison.BeforeRun != beforeId || exeComparison.AfterRun != afterId)
                    exeComparison = null;
            }
            stage = "comparison";
            var mainReviewPath = Path.Combine(output, "study", beforeId + "-" + afterId + "-main-review.json");
            EnsureNoRedirect(mainReviewPath);
            MainReview? mainReview = null;
            if (File.Exists(mainReviewPath))
            {
                mainReview = Read<MainReview>(mainReviewPath);
                if (mainReview.SchemaVersion != 1 || mainReview.BeforeRun != beforeId || mainReview.AfterRun != afterId)
                    throw new InvalidDataException();
            }
            var oldEntries = before.Entries.ToDictionary(e => e.Path, Paths);
            var newEntries = after.Entries.ToDictionary(e => e.Path, Paths);
            var added = after.Entries.Where(e => !oldEntries.ContainsKey(e.Path)).ToArray();
            var removed = before.Entries.Where(e => !newEntries.ContainsKey(e.Path)).ToArray();
            var changes = before.Entries.Where(e => newEntries.ContainsKey(e.Path))
                .Select(e => Change(e, newEntries[e.Path])).Where(c => c.Fields.Length != 0).ToArray();
            var beforeCoverage = ReadCoverage(Path.Combine(beforeDir, "topology.jsonl"));
            var afterCoverage = ReadCoverage(Path.Combine(afterDir, "topology.jsonl"));
            var reviews = assessment.Entries.OrderBy(a => a.Rank).Select(a =>
                Review(a, before, after, beforeCoverage.Observed, afterCoverage.Observed,
                    beforeCoverage.DirectExe.GetValueOrDefault(a.Path, -1), afterCoverage.DirectExe.GetValueOrDefault(a.Path, -1))).ToArray();
            var beforeProducts = before.Entries.Where(Product).ToDictionary(e => e.Path, Paths);
            var afterProducts = after.Entries.Where(Product).ToDictionary(e => e.Path, Paths);
            var oldComponents = Components(before).ToDictionary(c => c.ProductPath + "|" + c.Component.Path + "|" + c.Component.Kind, Paths);
            var newComponents = Components(after).ToDictionary(c => c.ProductPath + "|" + c.Component.Path + "|" + c.Component.Kind, Paths);
            var oldArtifacts = before.Artifacts.ToDictionary(a => a.Path + "|" + a.Kind, Paths);
            var newArtifacts = after.Artifacts.ToDictionary(a => a.Path + "|" + a.Kind, Paths);
            var oldIssues = GroupIssues(before.Issues);
            var newIssues = GroupIssues(after.Issues);
            var oldRoots = before.Roots.ToDictionary(r => r.Path, Paths);
            var newRoots = after.Roots.ToDictionary(r => r.Path, Paths);
            var artifactChanges = oldArtifacts.Keys.Where(newArtifacts.ContainsKey)
                .Where(k => !SameStrings(oldArtifacts[k].Evidence, newArtifacts[k].Evidence))
                .Select(k => new { before = oldArtifacts[k], after = newArtifacts[k] }).ToArray();
            var componentChanges = oldComponents.Keys.Where(newComponents.ContainsKey)
                .Where(k => !SameStrings(oldComponents[k].Component.Evidence, newComponents[k].Component.Evidence))
                .Select(k => new { before = oldComponents[k], after = newComponents[k] }).ToArray();
            var issueChanges = oldIssues.Keys.Where(newIssues.ContainsKey)
                .Where(k => oldIssues[k].Reason != newIssues[k].Reason)
                .Select(k => new { before = oldIssues[k], after = newIssues[k] }).ToArray();
            var extraChanges = new { artifactChanges, componentChanges, issueChanges };
            var changedFields = changes.SelectMany(c => c.Fields).GroupBy(x => x)
                .ToDictionary(g => g.Key, g => g.Count());
            var downgradedProducts = changes.Where(c => Product(c.Before) && !Product(c.After)).ToArray();
            var mainChanges = changes.Where(c => c.Before.MainExecutable != null && c.Fields.Contains("main-executable"))
                .Select(c => new MainChange(c.Path, c.Before.MainExecutable!, c.After.MainExecutable,
                    c.After.LaunchCandidates == null ? null : c.After.LaunchCandidates.Contains(c.Before.MainExecutable!, Paths),
                    c.Before.Status, c.After.Status, c.Before.Ambiguous, c.After.Ambiguous)).ToArray();
            var executableHypotheses = after.Entries.Where(e => e.ExecutableHypotheses != null)
                .Select(e => new { e.Path, e.LaunchCandidates, e.ExecutableHypotheses }).ToArray();
            var executableRoles = executableHypotheses.SelectMany(e => e.ExecutableHypotheses!)
                .GroupBy(e => e.Role).ToDictionary(g => g.Key, g => g.Count());
            var result = new
            {
                tool = "StrataRecognitionCompare", schemaVersion = 1, generatedUtc = DateTimeOffset.UtcNow,
                before = new { before.RunId, before.Complete, before.CoreModuleId, before.Roots, before.Metrics, before.StartedUtc, before.CompletedUtc,
                    reportHash = Hash(Path.Combine(beforeDir, "report.json")), topologyHash = Hash(Path.Combine(beforeDir, "topology.jsonl")),
                    coverage = beforeCoverage.Summary },
                after = new { after.RunId, after.Complete, after.CoreModuleId, after.Roots, after.Metrics, after.StartedUtc, after.CompletedUtc,
                    reportHash = Hash(Path.Combine(afterDir, "report.json")), topologyHash = Hash(Path.Combine(afterDir, "topology.jsonl")),
                    coverage = afterCoverage.Summary },
                assessmentHash = Hash(assessmentPath),
                rootsAdded = NewValues(newRoots, oldRoots), rootsRemoved = NewValues(oldRoots, newRoots),
                rootOriginChanges = before.Roots.Where(r => newRoots.TryGetValue(r.Path, out var n) &&
                    r.Origin != n.Origin).Select(r => new { r.Path, before = r.Origin, after = newRoots[r.Path].Origin }).ToArray(),
                entriesAdded = added, entriesRemoved = removed, entriesChanged = changes,
                productsAdded = NewValues(afterProducts, beforeProducts), productsRemoved = NewValues(beforeProducts, afterProducts),
                componentsAdded = NewValues(newComponents, oldComponents), componentsRemoved = NewValues(oldComponents, newComponents),
                artifactsAdded = NewValues(newArtifacts, oldArtifacts), artifactsRemoved = NewValues(oldArtifacts, newArtifacts),
                issuesAdded = NewValues(newIssues, oldIssues), issuesRemoved = NewValues(oldIssues, newIssues),
                artifactChanges, componentChanges, issueChanges, executableHypotheses, executableRoles, changedFields, downgradedProducts, mainChanges,
                independentExecutableComparison = exeComparison, independentMainReview = mainReview,
                mainReviewHash = mainReview == null ? null : Hash(mainReviewPath),
                executableReviewHash = exeReview == null ? null : Hash(exeReviewPath),
                executableComparisonHash = exeComparison == null ? null : Hash(exeComparisonPath),
                semantics = "Legacy ambiguity included insufficient evidence. New ambiguity means multiple viable launch targets. New fields absent in the baseline are not counted as changes.",
                reviews,
                highPriority = reviews.Where(r => Paths.Equals(r.Assessment.Priority, "high")).Select(r => r.Assessment.Rank).ToArray(),
                evaluatedBeforeFalsePositives = reviews.Where(r => r.BeforeEvaluation == "possible-false-positive").Select(r => r.Assessment.Rank).ToArray(),
                evaluatedAfterFalsePositives = reviews.Where(r => r.AfterEvaluation == "possible-false-positive").Select(r => r.Assessment.Rank).ToArray(),
                evaluatedBeforeMisses = reviews.Where(r => r.BeforeEvaluation == "possible-missed-product").Select(r => r.Assessment.Rank).ToArray(),
                evaluatedAfterMisses = reviews.Where(r => r.AfterEvaluation == "possible-missed-product").Select(r => r.Assessment.Rank).ToArray(),
                limitations = "Partial observations do not establish removal. Manual decisions cover only the reviewed queue and are not population accuracy."
            };
            stage = "render";
            var html = Render(result, extraChanges, beforeId, afterId, before, after, reviews, exeReview, exeComparison, mainReview,
                Path.GetFileName(exeReviewPath), Path.GetFileName(exeComparisonPath), downgradedProducts, mainChanges, changes, added, removed,
                NewValues(afterProducts, beforeProducts), NewValues(beforeProducts, afterProducts),
                NewValues(newComponents, oldComponents), NewValues(oldComponents, newComponents),
                NewValues(newArtifacts, oldArtifacts), NewValues(oldArtifacts, newArtifacts));
            stage = "publish";
            CheckOwned(output, "comparison.json", false);
            CheckOwned(output, "comparison.html", true);
            Publish(output, "comparison.json", JsonSerializer.Serialize(result, Json), false);
            Publish(output, "comparison.html", html, true);
            Console.WriteLine($"Comparison complete. Reviewed={reviews.Length}, High={result.highPriority.Length}, " +
                $"Added={added.Length}, Removed={removed.Length}, Changed={changes.Length}.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Comparison failed at {stage} ({ex.GetType().Name}). Check the run IDs, assessment and ignored output directory.");
            return 1;
        }
    }

    private static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException();

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static T[] NewValues<T>(Dictionary<string, T> a, Dictionary<string, T> b) =>
        a.Where(p => !b.ContainsKey(p.Key)).OrderBy(p => p.Key, Paths).Select(p => p.Value).ToArray();

    private static ComponentRecord[] Components(Report r) =>
        r.Entries.SelectMany(e => (e.Components ?? []).Select(c => new ComponentRecord(e.Path, c))).ToArray();

    private static bool Product(Entry? e) => e != null &&
        (Paths.Equals(e.Status, "Installed") || Paths.Equals(e.Status, "FolderRunnable"));

    private static EntryChange Change(Entry a, Entry b)
    {
        var fields = new List<string>();
        if (!Paths.Equals(a.Status, b.Status)) fields.Add("status");
        if (!Paths.Equals(a.MainExecutable, b.MainExecutable)) fields.Add("main-executable");
        if (a.Ambiguous != b.Ambiguous) fields.Add("ambiguity");
        if (!Paths.Equals(a.Type, b.Type)) fields.Add("type");
        if (a.Disposition != null && b.Disposition != null && !Paths.Equals(a.Disposition, b.Disposition)) fields.Add("disposition");
        if (a.LaunchCandidates != null && b.LaunchCandidates != null && !SameStrings(a.LaunchCandidates, b.LaunchCandidates)) fields.Add("launch-candidates");
        if (a.ReleasePaths != null && b.ReleasePaths != null && !SameStrings(a.ReleasePaths, b.ReleasePaths)) fields.Add("release-paths");
        if (a.Uncertainty != null && b.Uncertainty != null && !Paths.Equals(a.Uncertainty, b.Uncertainty)) fields.Add("uncertainty");
        if (!SameStrings(a.Evidence, b.Evidence)) fields.Add("evidence");
        if (!SameComponents(a.Components, b.Components)) fields.Add("components");
        if (a.ExecutableHypotheses != null && b.ExecutableHypotheses != null &&
            !SameHypotheses(a.ExecutableHypotheses, b.ExecutableHypotheses)) fields.Add("executable-hypotheses");
        return new(a.Path, a, b, fields.ToArray());
    }

    private static bool SameStrings(string[]? a, string[]? b) =>
        (a ?? []).OrderBy(x => x, Paths).SequenceEqual((b ?? []).OrderBy(x => x, Paths), Paths);

    private static bool SameComponents(Component[]? a, Component[]? b)
    {
        static string Key(Component c) => c.Path + "|" + c.Kind;
        var left = (a ?? []).OrderBy(Key, Paths).ToArray();
        var right = (b ?? []).OrderBy(Key, Paths).ToArray();
        return left.Length == right.Length && left.Zip(right).All(p =>
            Paths.Equals(Key(p.First), Key(p.Second)) && SameStrings(p.First.Evidence, p.Second.Evidence));
    }

    private static bool SameHypotheses(ExecutableHypothesis[] a, ExecutableHypothesis[] b)
    {
        var left = a.OrderBy(x => x.Path, Paths).ToArray();
        var right = b.OrderBy(x => x.Path, Paths).ToArray();
        return left.Length == right.Length && left.Zip(right).All(p =>
            Paths.Equals(p.First.Path, p.Second.Path) && Paths.Equals(p.First.Role, p.Second.Role) &&
            Paths.Equals(p.First.Group, p.Second.Group) && SameStrings(p.First.Evidence, p.Second.Evidence));
    }

    private static Dictionary<string, Issue> GroupIssues(Issue[] issues) =>
        issues.GroupBy(i => i.Path, Paths).ToDictionary(g => g.Key,
            g => new Issue(g.Key, string.Join(" | ", g.Select(i => i.Reason).Distinct().OrderBy(x => x))), Paths);

    private static bool Within(string path, string parent)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return Paths.Equals(p, root) || p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static ReviewResult Review(Assessment a, Report before, Report after,
        HashSet<string> beforeObserved, HashSet<string> afterObserved, int beforeDirectExe, int afterDirectExe)
    {
        var old = before.Entries.FirstOrDefault(e => Paths.Equals(e.Path, a.Path));
        var current = after.Entries.FirstOrDefault(e => Paths.Equals(e.Path, a.Path));
        var decision = a.Decision?.ToLowerInvariant() ?? "unknown";
        if (decision is not ("product" or "component" or "release" or "package" or "unknown"))
            throw new InvalidDataException();
        var expected = string.IsNullOrWhiteSpace(a.ExpectedProductPath) ? a.Path : a.ExpectedProductPath;
        string Evaluate(Report report, HashSet<string> observed, Entry? entry)
        {
            if (decision == "unknown") return "unresolved";
            var target = decision == "product" ? expected : a.Path;
            bool covered = observed.Contains(target) && report.Roots.Any(r => Within(target, r.Path))
                && !report.Issues.Any(i => Within(target, i.Path) || Within(i.Path, target));
            if (decision == "product" && report.Entries.Any(e => Paths.Equals(e.Path, target) && Product(e)))
                return "reported-product";
            if (!covered) return "unobserved-or-incomplete";
            if (decision == "product") return "possible-missed-product";
            if (Product(entry)) return "possible-false-positive";
            if (decision == "package" && report.Artifacts.Any(x => Paths.Equals(x.Path, a.Path)))
                return "artifact-supported";
            if (decision == "component" && report.Entries.SelectMany(e => e.Components ?? [])
                .Any(c => Paths.Equals(c.Path, a.Path) || Within(c.Path, a.Path)))
                return "component-supported";
            if (decision == "release" && report.Entries.Any(e => (e.ReleasePaths ?? [])
                .Any(p => Paths.Equals(p, a.Path))))
                return "release-supported";
            return entry == null ? "observed-without-entry" : "not-classified-as-product";
        }
        var fate = Product(old) && Product(current) ? "product status retained" :
            !Product(old) && Product(current) ? "became reported product" :
            Product(old) && !Product(current) ? (afterObserved.Contains(a.Path) ? "product status no longer reported" : "not observed after") :
            current == null ? (afterObserved.Contains(a.Path) ? "observed without entry" : "not observed after") : "still no product status";
        return new(a, old, current, fate, Evaluate(before, beforeObserved, old), Evaluate(after, afterObserved, current),
            beforeDirectExe < 0 ? null : beforeDirectExe, afterDirectExe < 0 ? null : afterDirectExe);
    }

    private sealed record CoverageRead(Coverage Summary, HashSet<string> Observed, Dictionary<string, int> DirectExe);
    private static CoverageRead ReadCoverage(string path)
    {
        int count = 0;
        var unique = new HashSet<string>(Paths);
        var observed = new HashSet<string>(Paths);
        var directExe = new Dictionary<string, int>(Paths);
        var excluded = new Dictionary<string, int>(Paths);
        var roots = new Dictionary<string, int>(Paths);
        foreach (var line in File.ReadLines(path))
        {
            using var doc = JsonDocument.Parse(line);
            var row = doc.RootElement;
            var p = row.GetProperty("path").GetString() ?? throw new InvalidDataException();
            var root = row.GetProperty("root").GetString() ?? throw new InvalidDataException();
            var reason = row.TryGetProperty("excludedReason", out var x) ? x.GetString() : null;
            var issue = row.TryGetProperty("issue", out var y) ? y.GetString() : null;
            var key = reason ?? "observed";
            if (reason == null && issue == null)
            {
                observed.Add(p);
                if (row.TryGetProperty("directExe", out var n)) directExe[p] = n.GetInt32();
            }
            excluded[key] = excluded.GetValueOrDefault(key) + 1;
            roots[root] = roots.GetValueOrDefault(root) + 1;
            unique.Add(p); count++;
        }
        return new(new(count, unique.Count, excluded, roots), observed, directExe);
    }

    private static void EnsureNoRedirect(string path)
    {
        for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static void CheckOwned(string dir, string name, bool html)
    {
        var path = Path.Combine(dir, name);
        EnsureNoRedirect(path);
        if (!File.Exists(path)) return;
        var owned = html ? File.ReadLines(path).FirstOrDefault() == "<!-- StrataRecognitionCompare:v1 -->" :
            Read<JsonElement>(path).GetProperty("tool").GetString() == "StrataRecognitionCompare";
        if (!owned) throw new IOException();
    }

    private static void ValidateOutput(string repo, string output)
    {
        for (string? p = output; p != null; p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        foreach (var name in new[] { "comparison.html", "comparison.json" })
        {
            var start = new System.Diagnostics.ProcessStartInfo("git")
            {
                WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "check-ignore", "--quiet", "--", Path.Combine("docs", "reports", name) })
                start.ArgumentList.Add(arg);
            using var git = System.Diagnostics.Process.Start(start) ?? throw new IOException();
            git.StandardOutput.ReadToEnd();
            git.StandardError.ReadToEnd();
            git.WaitForExit();
            if (git.ExitCode != 0) throw new IOException("Comparison output must be ignored and untracked.");
            var file = Path.Combine(output, name);
            if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException();
        }
    }
    private static void Publish(string dir, string name, string content, bool html)
    {
        var path = Path.Combine(dir, name);
        const string marker = "<!-- StrataRecognitionCompare:v1 -->";
        if (File.Exists(path))
        {
            var owned = html ? File.ReadLines(path).FirstOrDefault() == marker :
                Read<JsonElement>(path).GetProperty("tool").GetString() == "StrataRecognitionCompare";
            if (!owned) throw new IOException();
        }
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool own = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                own = true;
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes); stream.Flush(true);
            }
            File.Move(temp, path, overwrite: File.Exists(path));
        }
        finally { if (own && File.Exists(temp)) File.Delete(temp); }
    }

    private static string Render(object result, object extraChanges, string beforeId, string afterId, Report before, Report after, ReviewResult[] reviews,
        ExeReview? exeReview, ExeComparison? exeComparison, MainReview? mainReview, string exeReviewName, string exeComparisonName,
        EntryChange[] downgradedProducts, MainChange[] mainChanges,
        EntryChange[] changes, Entry[] added, Entry[] removed, Entry[] productsAdded, Entry[] productsRemoved, ComponentRecord[] componentsAdded,
        ComponentRecord[] componentsRemoved, Artifact[] artifactsAdded, Artifact[] artifactsRemoved)
    {
        static string E(object? s) => WebUtility.HtmlEncode(s?.ToString() ?? "");
        static string Detail(string title, object data) => "<details><summary>" + E(title) +
            "</summary><pre>" + E(JsonSerializer.Serialize(data, Json)) + "</pre></details>";
        static string State(Entry? e) => e == null ? "No entry" :
            e.Status + (e.Ambiguous ? " · ambiguous" : "") + " · " + (e.MainExecutable ?? "no main");
        static string Hypotheses(ReviewResult r)
        {
            var hypotheses = r.After?.ExecutableHypotheses;
            if (hypotheses == null) return "<p>No item-level values in the after report.</p>";
            var direct = hypotheses.Where(h => Paths.Equals(Path.GetDirectoryName(h.Path), r.Assessment.Path)).ToArray();
            var b = new StringBuilder("<p>Direct EXE observed by topology: " + E(r.AfterDirectExe) +
                " · direct hypotheses: " + direct.Length + " · all hypotheses: " + hypotheses.Length +
                ". The before report did not record per-EXE roles or groups.</p>");
            b.Append("<table><tr><th>Executable</th><th>Role</th><th>Group</th><th>Evidence</th></tr>");
            foreach (var h in hypotheses.OrderBy(h => h.Path, Paths))
                b.Append("<tr><td>").Append(E(h.Path)).Append("</td><td>").Append(E(h.Role))
                    .Append("</td><td>").Append(E(h.Group)).Append("</td><td>")
                    .Append(E(string.Join(" · ", h.Evidence ?? []))).Append("</td></tr>");
            return b.Append("</table>").ToString();
        }
        string Independent(ReviewResult row)
        {
            if (exeReview == null || exeComparison == null) return "<p>Independent per-EXE comparison unavailable.</p>";
            var metadata = exeReview.Executables.ToDictionary(x => x.GetProperty("path").GetString()!, Paths);
            var b = new StringBuilder("<h3>Independent per-EXE review</h3><p>Metadata was collected for the baseline review. Roles below come from the selected after report. Missing associations remain unresolved.</p>");
            b.Append("<table><tr><th>Executable</th><th>Metadata</th><th>Independent hypothesis</th><th>After roles / selection</th></tr>");
            foreach (var x in exeComparison.Executables.Where(x => x.GetProperty("candidateRanks").EnumerateArray()
                .Any(n => n.GetInt32() == row.Assessment.Rank)))
            {
                var path = x.GetProperty("path").GetString()!;
                metadata.TryGetValue(path, out var m);
                b.Append("<tr><td>").Append(E(path)).Append("</td><td>");
                if (m.ValueKind == JsonValueKind.Object)
                    foreach (var name in new[] { "companyName", "productName", "description", "originalFilename", "fileVersion" })
                        if (m.TryGetProperty(name, out var value)) b.Append(E(name + ": " + value.ToString())).Append("<br>");
                b.Append("</td><td>").Append(E(x.GetProperty("hypothesis").ToString())).Append("</td><td>")
                    .Append(E(x.GetProperty("afterRoles").ToString())).Append("<br>Selected: ")
                    .Append(E(x.GetProperty("selectedAfter").ToString())).Append("</td></tr>");
            }
            return b.Append("</table>").ToString();
        }
        static string Table(IEnumerable<ReviewResult> rows)
        {
            var b = new StringBuilder("<table><thead><tr><th>Rank / priority</th><th>Directory</th><th>Assessment</th><th>Before</th><th>After</th><th>Fate / evaluation</th></tr></thead><tbody>");
            foreach (var r in rows)
            {
                var a = r.Assessment;
                b.Append("<tr><td>").Append(E(a.Rank + " / " + a.Priority)).Append("</td><td><code>")
                    .Append(E(a.Path)).Append("</code>")
                    .Append($"<br><a href='#case-{a.Rank}'>EXE detail</a>")
                    .Append("</td><td>").Append(E(a.Decision + " / " + a.Confidence))
                    .Append("<br>").Append(E(a.RelativeTopology)).Append("<br>Expected: ").Append(E(a.ExpectedProductPath))
                    .Append("<br>").Append(E(string.Join("; ", a.Evidence ?? []))).Append("<br>Alternative: ")
                    .Append(E(a.Alternative)).Append("<br>Reason: ").Append(E(a.Reason)).Append("<br>Uncertainty: ").Append(E(a.Uncertainty))
                    .Append("</td><td>").Append(E(State(r.Before))).Append("</td><td>").Append(E(State(r.After)))
                    .Append("</td><td>").Append(E(r.Fate)).Append("<br>").Append(E(r.BeforeEvaluation + " → " + r.AfterEvaluation))
                    .Append("</td></tr>");
            }
            return b.Append("</tbody></table>").ToString();
        }
        var page = new StringBuilder("""
            <!-- StrataRecognitionCompare:v1 -->
            <!doctype html><html lang="en"><meta charset="utf-8"><title>Recognition comparison</title>
            <style>body{font:15px system-ui;margin:2rem;color:#20242a}table{border-collapse:collapse;width:100%}td,th{border:1px solid #ccd2d8;padding:.5rem;text-align:left;overflow-wrap:anywhere;vertical-align:top}th{background:#edf1f5}pre{white-space:pre-wrap;overflow-wrap:anywhere}code{overflow-wrap:anywhere}summary{cursor:pointer;padding:.5rem}</style><body>
            <h1>Recognition comparison</h1>
            <p>Both runs must be interpreted with their coverage and access issues. A missing entry is not proof of removal.
            Manual labels apply only to the reviewed queue and do not estimate population accuracy.</p>
            """);
        page.Append($"<p><a href='runs/{beforeId}/report.html'>Before report</a> · <a href='runs/{afterId}/report.html'>After report</a> · <a href='runs/{beforeId}/topology.jsonl'>Before topology</a> · <a href='runs/{afterId}/topology.jsonl'>After topology</a></p>");
        page.Append($"<p>Entries added {added.Length}, removed {removed.Length}, changed {changes.Length}. Reviewed {reviews.Length}.</p>");
        page.Append("<h2>High priority</h2>").Append(Table(reviews.Where(r => Paths.Equals(r.Assessment.Priority, "high"))));
        page.Append("<h2>All reviewed directories</h2>").Append(Table(reviews));
        page.Append("<h2>Multi-executable cases</h2><p>Direct topology counts and item-level hypotheses have different scopes. Roles and groups are hypotheses, and the baseline did not record them.</p>");
        foreach (var r in reviews.Where(r => r.BeforeDirectExe >= 45 || r.AfterDirectExe >= 45))
            page.Append($"<details open id='case-{r.Assessment.Rank}'><summary>Rank {r.Assessment.Rank} · {E(r.Assessment.Path)}</summary>")
                .Append(Hypotheses(r)).Append(Independent(r)).Append("</details>");
        page.Append("<h2>Other reviewed EXE cases</h2>");
        foreach (var r in reviews.Where(r => !(r.BeforeDirectExe >= 45 || r.AfterDirectExe >= 45)))
            page.Append($"<details id='case-{r.Assessment.Rank}'><summary>Rank {r.Assessment.Rank} · {E(r.Assessment.Path)}</summary>")
                .Append(Hypotheses(r)).Append(Independent(r)).Append("</details>");
        if (exeComparison != null)
            page.Append($"<p><a href='study/{E(exeReviewName)}'>Independent review JSON</a> · <a href='study/{E(exeComparisonName)}'>Per-EXE comparison</a></p>");
        page.Append("<h2>All after-run EXE hypotheses</h2>");
        foreach (var e in after.Entries.Where(e => e.ExecutableHypotheses is { Length: > 0 }).OrderBy(e => e.Path, Paths))
            page.Append(Detail(e.Path + " (" + e.ExecutableHypotheses!.Length + ")", new { e.LaunchCandidates, e.ExecutableHypotheses }));
        page.Append("<h2>Assessment results</h2><p>Evaluations apply to the independently reviewed rows only.</p>");
        foreach (var (label, values) in new[]
        {
            ("Before possible false positives", reviews.Where(r => r.BeforeEvaluation == "possible-false-positive")),
            ("After possible false positives", reviews.Where(r => r.AfterEvaluation == "possible-false-positive")),
            ("Before possible missed products", reviews.Where(r => r.BeforeEvaluation == "possible-missed-product")),
            ("After possible missed products", reviews.Where(r => r.AfterEvaluation == "possible-missed-product"))
        })
            page.Append("<details><summary>").Append(E(label + " (" + values.Count() + ")"))
                .Append("</summary>").Append(Table(values)).Append("</details>");
        page.Append("<h2>Product status</h2>").Append(Detail("Products added", productsAdded))
            .Append(Detail("Products removed from classification", productsRemoved));
        page.Append("<h2>Run metrics</h2>").Append(Detail("Before metrics", before.Metrics))
            .Append(Detail("After metrics", after.Metrics));
        page.Append("<h2>Entry changes</h2><p>Only fields present in both reports count as changes. Legacy ambiguity also included insufficient evidence; new ambiguity denotes multiple viable launch targets. New fields have no baseline values.</p>").Append(Detail("Added entries", added)).Append(Detail("Removed entries", removed)).Append(Detail("Changed entries", changes));
        page.Append("<h2>Previous main executables and downgraded products</h2>")
            .Append(Detail("Products no longer reported as products", downgradedProducts))
            .Append(Detail("Previous main changed or cleared", mainChanges));
        if (mainReview != null)
        {
            page.Append($"<p><a href='study/{beforeId}-{afterId}-main-review.json'>Independent main review</a></p>");
            foreach (var category in mainReview.Entries.GroupBy(e => e.GetProperty("category").GetString() ?? "Unresolved"))
                page.Append(Detail("Independent review · " + category.Key + " (" + category.Count() + ")", category.ToArray()));
        }
        page.Append("<h2>Components and artifacts</h2>").Append(Detail("Components added", componentsAdded))
            .Append(Detail("Components removed", componentsRemoved)).Append(Detail("Artifacts added", artifactsAdded))
            .Append(Detail("Artifacts removed", artifactsRemoved)).Append(Detail("Evidence and issue changes", extraChanges));
        page.Append("<h2>Coverage, issues, timing and evaluation</h2>")
            .Append(Detail("Complete machine comparison", result)).Append("</body></html>");
        return page.ToString();
    }
}

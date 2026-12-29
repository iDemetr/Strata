using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CORE.Library;

namespace RecognitionReport;

internal static class ReportRunner
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true
    };
    private static readonly JsonSerializerOptions LineJson = new(Json) { WriteIndented = false };
    private const string Owner = "StrataRecognitionReport:v1";
    private static readonly Regex Header = new(@"^<!-- StrataRecognitionReport:v1 run=(\d{8}T\d{9}Z-[a-f0-9]{8}) -->$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    internal static RunReport Run(ReportRoot[] roots, string output)
    {
        var started = DateTimeOffset.UtcNow;
        var id = started.ToString("yyyyMMdd'T'HHmmssfff'Z'") + "-" + Guid.NewGuid().ToString("N")[..8];
        var issues = new List<ReportIssue>();
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var safeRoots = roots.Where(root => RootSelection.SafeForCore(root, issues)).ToArray();
        var timer = Stopwatch.StartNew();
        DiscoveryEntry[] entries = [];
        DiscoveredArtifact[] artifacts = [];
        if (safeRoots.Length > 0)
        {
            var discovery = ApplicationDiscovery.Browse(safeRoots.Select(r => r.Path));
            entries = discovery.Entries.ToArray();
            artifacts = discovery.Artifacts.ToArray();
            issues.AddRange(discovery.Issues.Select(i => new ReportIssue(i.Path, i.Reason)));
        }
        var browseMs = timer.ElapsedMilliseconds;
        timer.Restart();
        var statuses = entries.ToDictionary(e => e.Path, e => e.Status + "|" + e.Ambiguous.ToString().ToLowerInvariant(),
            StringComparer.OrdinalIgnoreCase);
        var topology = Topology.Collect(safeRoots, statuses, issues);
        var topologyMs = timer.ElapsedMilliseconds;
        var uniqueIssues = issues.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var complete = uniqueIssues.Length == 0 && safeRoots.Length == roots.Length;
        var previous = Previous(output);
        var delta = Compare(roots, entries, artifacts, complete, previous);
        using var process = Process.GetCurrentProcess();
        var metrics = new ReportMetrics(roots.Length, entries.Length,
            entries.Count(e => e.Status != DiscoveryStatus.InsufficientEvidence),
            entries.Count(e => e.Status == DiscoveryStatus.InsufficientEvidence),
            entries.Count(e => e.Ambiguous), entries.Sum(e => e.Components.Length), artifacts.Length,
            uniqueIssues.Length, topology.Length, browseMs, topologyMs,
            GC.GetTotalAllocatedBytes(precise: true) - allocated, process.PeakWorkingSet64);
        var report = new RunReport(1, id, started, DateTimeOffset.UtcNow, complete,
            typeof(ApplicationDiscovery).Assembly.ManifestModule.ModuleVersionId.ToString(),
            roots, entries, artifacts, uniqueIssues, metrics, delta);
        Publish(output, report, topology);
        return report;
    }

    private static RunReport? Previous(string output)
    {
        var latest = Path.Combine(output, "latest-complete.html");
        if (!File.Exists(latest)) return null;
        var match = Header.Match(File.ReadLines(latest).FirstOrDefault() ?? "");
        if (!match.Success) throw new IOException("The latest-complete file is not owned by this tool.");
        var path = Path.Combine(output, "runs", match.Groups[1].Value, "report.json");
        var previous = JsonSerializer.Deserialize<RunReport>(File.ReadAllText(path), Json);
        if (previous is null || previous.SchemaVersion != 1 || !previous.Complete || previous.RunId != match.Groups[1].Value)
            throw new InvalidDataException("The previous complete report is invalid.");
        return previous;
    }

    internal static ReportDelta Compare(ReportRoot[] roots, DiscoveryEntry[] entries, DiscoveredArtifact[] artifacts,
        bool complete, RunReport? previous)
    {
        ReportDelta None(string reason) => new(false, reason, previous?.RunId, [], [], [], [], []);
        if (!complete) return None("Partial observation. No disappearance or change is inferred.");
        if (previous == null) return None("No previous complete run is available.");
        var comparer = StringComparer.OrdinalIgnoreCase;
        if (!roots.Select(r => r.Path + "|" + r.Origin).ToHashSet(comparer)
                .SetEquals(previous.Roots.Select(r => r.Path + "|" + r.Origin)))
            return None("The selected roots or their origins differ from the last complete run.");
        var old = previous.Entries.ToDictionary(e => e.Path, comparer);
        var current = entries.ToDictionary(e => e.Path, comparer);
        static string Signature(DiscoveryEntry e) => JsonSerializer.Serialize(new
        {
            e.Type, e.Status, e.Ambiguous, e.MainExecutable, e.Evidence, e.Components
        }, Json);
        var changed = current.Keys.Where(p => old.ContainsKey(p) && Signature(old[p]) != Signature(current[p])).ToArray();
        var oldArtifacts = previous.Artifacts.Select(a => a.Path).ToHashSet(comparer);
        var newArtifacts = artifacts.Select(a => a.Path).ToHashSet(comparer);
        var core = previous.CoreModuleId == typeof(ApplicationDiscovery).Assembly.ManifestModule.ModuleVersionId.ToString()
            ? "Same CORE build." : "CORE build changed; classification differences may reflect code changes.";
        return new(true, "Compared with the last complete run on the same roots. " + core, previous.RunId,
            current.Keys.Except(old.Keys, comparer).ToArray(), old.Keys.Except(current.Keys, comparer).ToArray(),
            changed, newArtifacts.Except(oldArtifacts, comparer).ToArray(), oldArtifacts.Except(newArtifacts, comparer).ToArray());
    }

    private static void Publish(string output, RunReport report, TopologyRow[] topology)
    {
        var runs = Path.Combine(output, "runs");
        Directory.CreateDirectory(runs);
        var run = Path.Combine(runs, report.RunId);
        if (Directory.Exists(run) || File.Exists(run)) throw new IOException("Run ID already exists.");
        Directory.CreateDirectory(run);
        WriteNew(Path.Combine(run, "report.json"), JsonSerializer.Serialize(report, Json));
        WriteNew(Path.Combine(run, "report.md"), ReportRendering.Markdown(report));
        using (var stream = new FileStream(Path.Combine(run, "topology.jsonl"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            foreach (var row in topology) writer.WriteLine(JsonSerializer.Serialize(row, LineJson));
        WriteNew(Path.Combine(run, "report.html"), ReportRendering.Html(report, "", false));
        var completePath = Path.Combine(output, "latest-complete.html");
        var latestPath = Path.Combine(output, "latest.html");
        // Validate both destinations before changing either pointer.
        CheckPointer(latestPath);
        CheckPointer(completePath);
        var html = ReportRendering.Html(report, "runs/" + report.RunId + "/", report.Complete || File.Exists(completePath));
        if (report.Complete) ReplacePointer(completePath, html);
        ReplacePointer(latestPath, html);
    }

    private static void CheckPointer(string path)
    {
        if (File.Exists(path) && !Header.IsMatch(File.ReadLines(path).FirstOrDefault() ?? ""))
            throw new IOException("An existing report pointer is not owned by this tool.");
    }

    private static void ReplacePointer(string path, string content)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteNew(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void WriteNew(string path, string content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    internal static void PrepareOutput(string output, string repo, ReportRoot[] roots)
    {
        output = Path.GetFullPath(output);
        if (roots.Any(root => RootSelection.IsWithin(output, root.Path) || RootSelection.IsWithin(root.Path, output)))
            throw new ArgumentException("Output and scanned roots must not overlap.");
        for (var dir = new DirectoryInfo(output); dir != null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Output cannot pass through a reparse point.");
        if (RootSelection.IsWithin(output, repo))
        {
            var relative = Path.GetRelativePath(repo, output);
            var allowed = Path.Combine("docs", "reports");
            var local = Path.Combine("tools", "RecognitionReport", ".local");
            if (!RootSelection.IsWithin(output, Path.Combine(repo, allowed)) &&
                !RootSelection.IsWithin(output, Path.Combine(repo, local)))
                throw new IOException("Repository output must be under ignored docs/reports or tool .local.");
            var probe = Path.Combine(relative, "latest.html");
            if (Git(repo, "check-ignore", "--no-index", "-q", "--", probe).ExitCode != 0 ||
                Git(repo, "check-ignore", "--no-index", "-q", "--", Path.Combine(relative, "runs", "probe", "report.json")).ExitCode != 0 ||
                Git(repo, "ls-files", "--", relative).Output.Length != 0)
                throw new IOException("Repository output must be ignored and contain no tracked files.");
        }
        Directory.CreateDirectory(output);
        var marker = Path.Combine(output, ".recognition-report");
        if (File.Exists(marker))
        {
            if (File.ReadAllText(marker) != Owner) throw new IOException("Unrecognized output marker.");
        }
        else
        {
            if (Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Output directory is not empty and has no tool marker.");
            WriteNew(marker, Owner);
        }
    }

    private static (int ExitCode, string Output) Git(string repo, params string[] args)
    {
        var start = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = repo };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Cannot run git.");
        var output = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }
}
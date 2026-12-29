using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class Program
{
    private static readonly Regex RunId = new(@"^\d{8}T\d{9}Z-[a-f0-9]{8}$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static int StudyLatest()
    {
        var repo = Directory.GetCurrentDirectory();
        if ((!Directory.Exists(Path.Combine(repo, ".git")) && !File.Exists(Path.Combine(repo, ".git"))) ||
            !File.Exists(Path.Combine(repo, "tools", "TopologyStudy", "TopologyStudy.csproj")))
            throw new InvalidOperationException();

        var runs = Path.Combine(repo, "docs", "reports", "runs");
        var study = Path.Combine(repo, "docs", "reports", "study");
        EnsureNoRedirect(runs);
        EnsureNoRedirect(study);
        var pointer = Path.Combine(repo, "docs", "reports", "latest.html");
        EnsureNoRedirect(pointer);
        var header = File.ReadLines(pointer).FirstOrDefault() ?? throw new InvalidDataException();
        const string prefix = "<!-- StrataRecognitionReport:v1 run=";
        const string suffix = " -->";
        if (!header.StartsWith(prefix, StringComparison.Ordinal) ||
            !header.EndsWith(suffix, StringComparison.Ordinal)) throw new InvalidDataException();
        var id = header[prefix.Length..^suffix.Length];
        if (!RunId.IsMatch(id)) throw new InvalidDataException();
        var run = Path.Combine(runs, id);
        EnsureNoRedirect(run);
        var report = Path.Combine(run, "report.json");
        var topology = Path.Combine(run, "topology.jsonl");
        EnsureNoRedirect(report);
        EnsureNoRedirect(topology);
        using (var json = JsonDocument.Parse(File.ReadAllText(report)))
            if (Text(json.RootElement, "runId") != id) throw new InvalidDataException();

        var review = Analyze(report, topology);
        var jsonPath = Path.Combine(study, id + ".json");
        var summaryPath = Path.Combine(study, id + ".md");
        var reviewPath = Path.Combine(study, id + "-review.md");
        foreach (var target in new[] { jsonPath, summaryPath, reviewPath })
        {
            EnsureNoRedirect(target);
            RequireIgnored(repo, target);
        }
        Directory.CreateDirectory(study);
        EnsureNoRedirect(study);
        int created = 0;
        if (WriteNew(jsonPath, CountsJson())) created++;
        if (WriteNew(summaryPath, Summary(id))) created++;
        if (WriteNew(reviewPath, Review(review))) created++;
        Console.WriteLine($"StudyCreated={created} Preserved={3 - created} ReviewRows={review.Count}");
        return 0;
    }

    private static void EnsureNoRedirect(string path)
    {
        for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Redirects are not allowed.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static void RequireIgnored(string repo, string target)
    {
        var relative = Path.GetRelativePath(repo, target);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException();
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "check-ignore", "--quiet", "--", relative }) info.ArgumentList.Add(arg);
        using var git = Process.Start(info) ?? throw new IOException();
        git.StandardOutput.ReadToEnd();
        git.StandardError.ReadToEnd();
        git.WaitForExit();
        if (git.ExitCode != 0) throw new IOException("Study output must be ignored and untracked.");
    }

    // Existing files may contain manual review notes. Never replace them.
    private static bool WriteNew(string path, string content)
    {
        if (File.Exists(path)) return false;
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, path, overwrite: false);
            return true;
        }
        finally { if (ownsTemp) File.Delete(temp); }
    }

    private static int Count(string key) => Counts.GetValueOrDefault(key);

    private static string Summary(string id) => $"""
        # Topology study

        Run: {id}

        This study may be partial. Check the source report's completeness flag
        and issues before interpreting counts. No directory counts establish
        installation identity or measured accuracy.

        | Measure | Count |
        | --- | ---: |
        | Selected roots | {Count("census.roots")} |
        | Topology rows | {Count("rows.total")} |
        | Observed rows | {Count("rows.observed")} |
        | Personal exclusions | {Count("rows.personal")} |
        | Reparse exclusions | {Count("rows.reparse")} |
        | Access failures | {Count("rows.access")} |
        | Discovery entries | {Count("entries.total")} |
        | Products | {Count("products.total")} |
        | EXE directories without a discovery entry | {Count("exe-bearing.no-entry")} |
        | Non-utility directories below products | {Count("unmapped-nonutility.under-product")} |
        | Non-utility directories outside products | {Count("unmapped-nonutility.outside-product")} |
        | Outside with at least one marker | {Count("unmapped-nonutility.outside-product.any-marker")} |
        | Outside with multiple markers | {Count("unmapped-nonutility.outside-product.multiple-markers")} |

        See [{id}.json]({id}.json) for all aggregate counts and
        [manual review]({id}-review.md) for the private queue. Marker counts
        overlap. A non-utility executable can be a component or SDK tool.

        """;

    private static string Review(List<Row> rows)
    {
        static int Signals(Row r) => (r.Matched > 0 ? 1 : 0) + (r.Game ? 1 : 0) + (r.Uninstaller ? 1 : 0);
        var text = new StringBuilder("""
            # Private manual review queue

            Keep this file local. Rows have a non-utility EXE, no discovery entry,
            and lie outside discovered product directories. Review as product,
            component, SDK tool, copy or unknown. Do not execute files.

            | Rank | Directory | Depth | Non-utility EXEs | Markers | Other flags | Manual review |
            | ---: | --- | ---: | ---: | --- | --- | --- |
            """);
        text.AppendLine();
        int rank = 0;
        foreach (var row in rows.OrderByDescending(Signals).ThenBy(r => r.Path, Paths))
        {
            var markers = new List<string>();
            if (row.Matched > 0) markers.Add("name-match");
            if (row.Game) markers.Add("game");
            if (row.Uninstaller) markers.Add("uninstaller");
            var flags = new List<string>();
            if (row.Version) flags.Add("version-like");
            if (row.Guid) flags.Add("guid-like");
            if (row.System) flags.Add("system-like");
            if (row.Maintenance) flags.Add("maintenance-like");
            var path = WebUtility.HtmlEncode(row.Path).Replace("|", "&#124;").Replace("`", "&#96;");
            text.AppendLine($"| {++rank} | <code>{path}</code> | {row.Depth} | {row.NonUtility} | {string.Join(", ", markers)} | {string.Join(", ", flags)} | [ ] |");
        }
        return text.ToString();
    }
}

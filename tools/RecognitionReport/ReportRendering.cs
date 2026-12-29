using System.Net;
using System.Text;

namespace RecognitionReport;

internal static class ReportRendering
{
    internal static string Html(RunReport report, string prefix, bool hasComplete)
    {
        static string E(object? value) => WebUtility.HtmlEncode(value?.ToString() ?? "");
        static string Paths(IEnumerable<string> paths) => string.Join("", paths.Select(p => "<li>" + E(p) + "</li>"));
        var b = new StringBuilder();
        b.AppendLine("<!-- StrataRecognitionReport:v1 run=" + report.RunId + " -->");
        b.AppendLine("""
            <!doctype html><html lang="en"><meta charset="utf-8"><title>Strata recognition report</title>
            <style>
            body{font:15px system-ui;margin:2rem;max-width:1250px;color:#20242a}
            table{border-collapse:collapse;width:100%}td,th{padding:.5rem;border:1px solid #ccd2d8;text-align:left;overflow-wrap:anywhere}
            th{background:#edf1f5}input{padding:.5rem;width:min(36rem,90%)}.partial{color:#a03900}.ok{color:#166534}
            code{overflow-wrap:anywhere}details{margin:.4rem 0}li{overflow-wrap:anywhere}
            </style><body>
            """);
        b.AppendLine($"<h1>Strata recognition report</h1><p class='{(report.Complete ? "ok" : "partial")}'><strong>{(report.Complete ? "Complete" : "Partial")} run</strong> · {E(report.RunId)}</p>");
        b.AppendLine($"<p><a href='{prefix}report.json'>JSON</a> · <a href='{prefix}report.md'>Markdown</a> · <a href='{prefix}topology.jsonl'>Topology JSONL</a></p>");
        if (hasComplete && prefix.Length != 0) b.AppendLine("<p><a href='latest-complete.html'>Last complete run</a></p>");
        var m = report.Metrics;
        b.AppendLine($"<p>Roots {m.Roots} · products {m.Products} · insufficient {m.Insufficient} · ambiguous {m.Ambiguous} · components {m.Components} · artifacts {m.Artifacts} · issues {m.Issues}</p>");
        b.AppendLine($"<p>CORE {E(report.CoreModuleId)} · browse {m.BrowseMilliseconds} ms · topology {m.TopologyMilliseconds} ms · allocated {m.AllocatedBytes:N0} bytes · peak working set {m.PeakWorkingSetBytes:N0} bytes</p>");
        b.AppendLine("<h2>Selected roots</h2><ul>" + string.Join("", report.Roots.Select(r => $"<li>{E(r.Origin)} — <code>{E(r.Path)}</code></li>")) + "</ul>");
        b.AppendLine($"<h2>Changes</h2><p>{E(report.Delta.Explanation)}</p>");
        foreach (var (label, paths) in new[] { ("Added", report.Delta.Added), ("Missing", report.Delta.Missing),
            ("Changed", report.Delta.Changed), ("Artifacts added", report.Delta.ArtifactsAdded), ("Artifacts missing", report.Delta.ArtifactsMissing) })
            b.AppendLine($"<details><summary>{label} ({paths.Length})</summary><ul>{Paths(paths)}</ul></details>");
        b.AppendLine("<h2>Read issues</h2><p>Partial runs cannot establish that a product disappeared.</p><ul>" +
            string.Join("", report.Issues.Select(i => $"<li><code>{E(i.Path)}</code> — {E(i.Reason)}</li>")) + "</ul>");
        b.AppendLine("<h2>Discovery entries</h2><p>Search path, status, evidence or component.</p><input id='filter' placeholder='Filter entries'>");
        b.AppendLine("<table id='entries'><thead><tr><th>Path / type</th><th>Status</th><th>Evidence</th></tr></thead><tbody>");
        foreach (var e in report.Entries.OrderBy(e => e.Status == CORE.Library.DiscoveryStatus.InsufficientEvidence ? 0 : 1)
                     .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase))
        {
            var evidence = string.Join("", e.Evidence.Select(v => "<li>" + E(v) + "</li>"));
            var hypotheses = e.ExecutableHypotheses.Length == 0 ? "" :
                "<li><details><summary>Executable hypotheses (" + e.ExecutableHypotheses.Length +
                ")</summary><ul>" + string.Join("", e.ExecutableHypotheses.Select(h =>
                    $"<li><code>{E(h.Path)}</code> · {E(h.Role)} · group {E(h.Group)} · {E(string.Join(", ", h.Evidence))}</li>")) +
                "</ul></details></li>";
            var components = string.Join("", e.Components.Select(c =>
                $"<li>{E(c.Kind)} — {E(c.Path)} ({E(string.Join(", ", c.Evidence))})</li>"));
            b.AppendLine($"<tr><td><code>{E(e.Path)}</code><br>{E(e.Type)}</td><td>{E(e.Status)}{(e.Ambiguous ? " · ambiguous" : "")}</td><td><ul>{evidence}{components}{hypotheses}</ul></td></tr>");
        }
        b.AppendLine("</tbody></table><h2>Artifacts</h2><table><tr><th>Path</th><th>Kind</th><th>Evidence</th></tr>");
        foreach (var a in report.Artifacts)
            b.AppendLine($"<tr><td>{E(a.Path)}</td><td>{E(a.Kind)}</td><td>{E(string.Join(", ", a.Evidence))}</td></tr>");
        b.AppendLine("""
            </table><script>
            document.getElementById('filter').addEventListener('input',function(){
              const q=this.value.toLowerCase();
              document.querySelectorAll('#entries tbody tr').forEach(r=>r.hidden=!r.textContent.toLowerCase().includes(q));
            });
            </script></body></html>
            """);
        return b.ToString();
    }

    internal static string Markdown(RunReport r)
    {
        static string M(string value) => value.Replace("\r", " ").Replace("\n", " ").Replace("|", "\\|").Replace((char)96, '\'');
        var b = new StringBuilder();
        b.AppendLine("# Strata recognition report").AppendLine()
            .AppendLine($"Run: {r.RunId} · {(r.Complete ? "Complete" : "Partial")}").AppendLine()
            .AppendLine($"Products {r.Metrics.Products}, insufficient {r.Metrics.Insufficient}, ambiguous {r.Metrics.Ambiguous}, artifacts {r.Metrics.Artifacts}, issues {r.Metrics.Issues}.")
            .AppendLine().AppendLine("## Coverage").AppendLine();
        foreach (var root in r.Roots) b.AppendLine($"- {M(root.Origin)} — {M(root.Path)}");
        b.AppendLine().AppendLine("## Read issues").AppendLine();
        foreach (var i in r.Issues) b.AppendLine($"- {M(i.Path)} — {M(i.Reason)}");
        b.AppendLine().AppendLine("## Uncertain entries").AppendLine();
        foreach (var e in r.Entries.Where(e => e.Ambiguous || e.Status == CORE.Library.DiscoveryStatus.InsufficientEvidence))
            b.AppendLine($"- {M(e.Path)} — {e.Status}: {M(string.Join("; ", e.Evidence))}");
        b.AppendLine().AppendLine("## Changes").AppendLine().AppendLine(M(r.Delta.Explanation))
            .AppendLine($"Added {r.Delta.Added.Length}, missing {r.Delta.Missing.Length}, changed {r.Delta.Changed.Length}.")
            .AppendLine($"Artifact additions {r.Delta.ArtifactsAdded.Length}, missing {r.Delta.ArtifactsMissing.Length}.")
            .AppendLine().AppendLine("See report.json for full evidence and topology.jsonl for bounded structural observations.");
        return b.ToString();
    }
}
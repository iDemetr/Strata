namespace RecognitionReport;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--self-test"]) return SelfTests.Run();
            if (args.Length == 0 || args is ["--help"] or ["-h"])
            {
                Console.WriteLine("RecognitionReport --standard [--root <program-collection> ...] [--output <private-directory>]");
                Console.WriteLine("RecognitionReport --root <program-collection> [--root <program-collection> ...] [--output <private-directory>]");
                Console.WriteLine("RecognitionReport --self-test");
                return args.Length == 0 ? 2 : 0;
            }
            var roots = new List<string>();
            var standard = false;
            string? output = null;
            for (var i = 0; i < args.Length; i++)
            {
                string Value()
                {
                    if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("Missing option value.");
                    return args[i];
                }
                switch (args[i])
                {
                    case "--standard" when !standard: standard = true; break;
                    case "--root": roots.Add(Value()); break;
                    case "--output" when output == null: output = Value(); break;
                    default: throw new ArgumentException("Unknown or repeated option.");
                }
            }
            var repo = FindRepository();
            var selected = RootSelection.Select(roots, standard);
            output = Path.GetFullPath(output ?? Path.Combine(repo, "docs", "reports"));
            ReportRunner.PrepareOutput(output, repo, selected);
            var report = ReportRunner.Run(selected, output);
            Console.WriteLine($"{(report.Complete ? "Complete" : "Partial")} run {report.RunId}: " +
                $"{report.Metrics.Products} products, {report.Metrics.Artifacts} artifacts, {report.Metrics.Issues} issues.");
            Console.WriteLine("Open latest.html in the report directory. Raw paths remain in local reports.");
            return report.Complete ? 0 : 1;
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            // Error messages can contain private paths. Keep them out of console logs.
            Console.Error.WriteLine("Report failed (" + ex.GetType().Name + "). Existing published reports were preserved.");
            return 1;
        }
    }

    private static string FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Strata.slnx"))) return dir.FullName;
        throw new IOException("Cannot locate the Strata repository.");
    }
}
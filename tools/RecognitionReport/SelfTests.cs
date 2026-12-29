using CORE.Library;

namespace RecognitionReport;

internal static class SelfTests
{
    internal static int Run()
    {
        var temp = Directory.CreateTempSubdirectory("StrataRecognitionSelfTest-");
        try
        {
            var collection = temp.CreateSubdirectory("Collection").FullName;
            var game = Directory.CreateDirectory(Path.Combine(collection, "Games", "Studio", "Orbit")).FullName;
            File.WriteAllText(Path.Combine(game, "Orbit.exe"), "");
            File.WriteAllText(Path.Combine(game, "UnityPlayer.dll"), "");
            var updater = Directory.CreateDirectory(Path.Combine(game, "Updater")).FullName;
            File.WriteAllText(Path.Combine(updater, "Updater.exe"), "");
            var installer = Directory.CreateDirectory(Path.Combine(collection, "Installer")).FullName;
            File.WriteAllText(Path.Combine(installer, "FooSetup.exe"), "");
            File.WriteAllText(Path.Combine(collection, "package.msix"), "");
            var output = Path.Combine(temp.FullName, "Reports");
            ReportRoot[] roots = [new(collection, "Explicit")];
            ReportRunner.PrepareOutput(output, Path.Combine(temp.FullName, "FakeRepo"), roots);
            var first = ReportRunner.Run(roots, output);
            Require(first.Complete && first.Metrics.Products == 1 && first.Metrics.Components == 1, "product and component");
            Require(first.Artifacts.Any(a => a.Kind == DiscoveredArtifactKind.PackageArchive), "artifact");
            Require(first.Entries.Any(e => e.Path == installer && e.Status == DiscoveryStatus.InsufficientEvidence), "negative");
            Require(File.ReadLines(Path.Combine(output, "runs", first.RunId, "topology.jsonl")).Any(), "topology");
            var second = ReportRunner.Run(roots, output);
            Require(second.Delta.Comparable && second.Delta.Added.Length == 0, "comparison");
            var previous = File.ReadAllBytes(Path.Combine(output, "latest-complete.html"));
            var partial = ReportRunner.Run([new(Path.Combine(temp.FullName, "Missing"), "Explicit")], output);
            Require(!partial.Complete && !partial.Delta.Comparable, "partial");
            Require(previous.SequenceEqual(File.ReadAllBytes(Path.Combine(output, "latest-complete.html"))), "preserve complete");
            Require(File.ReadAllText(Path.Combine(output, "latest.html")).Contains(partial.RunId), "latest attempt");
            var foreign = Directory.CreateDirectory(Path.Combine(temp.FullName, "Foreign")).FullName;
            File.WriteAllText(Path.Combine(foreign, "keep.txt"), "keep");
            var rejected = false;
            try { ReportRunner.PrepareOutput(foreign, Path.Combine(temp.FullName, "FakeRepo"), roots); }
            catch (IOException) { rejected = true; }
            Require(rejected && File.ReadAllText(Path.Combine(foreign, "keep.txt")) == "keep", "protect foreign output");
            Console.WriteLine("Self-test PASS.");
            return 0;
        }
        finally
        {
            // Delete only the unique directory created by this self-test.
            var full = Path.GetFullPath(temp.FullName);
            if (Path.GetFileName(full).StartsWith("StrataRecognitionSelfTest-", StringComparison.Ordinal) &&
                string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
                Directory.Delete(full, recursive: true);
        }
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Self-test failed: " + name);
    }
}
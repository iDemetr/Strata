using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CORE.ConfigsAndPolicy;
using CORE.Library;
using CORE.Logic.Scanners.FSScanner;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

// A repeatable diagnostic, not a time threshold for CI.
public sealed class DiscoveryComparisonTests(ITestOutputHelper output)
{
    [Fact]
    public void CompareImmediateChildren()
    {
        var root = Directory.CreateTempSubdirectory("StrataComparison-");
        try
        {
            string PathAt(string path) => Path.Combine(root.FullName, path);
            void Add(string path, params string[] files)
            {
                var folder = Directory.CreateDirectory(PathAt(path));
                foreach (var file in files)
                    File.WriteAllText(Path.Combine(folder.FullName, file), "");
            }

            // Declare product directories independently of either scanner.
            // A bin directory contains an executable but is not itself a product.
            var expectedRelative = new[]
            {
                @"CollectionA\Orbit", @"CollectionA\InkPad", @"CollectionA\Vector",
                @"CollectionA\Nova", @"CollectionB\Atlas",
                @"CollectionA\Publisher\Sketch", @"CollectionA\Publisher\Paint"
            };
            var expected = expectedRelative.Select(PathAt).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Add(@"CollectionA\Orbit", "Orbit.exe", "UnityPlayer.dll", "Updater.exe");
            Add(@"CollectionA\InkPad", "InkPad.exe", "settings.json");
            Add(@"CollectionA\Vector");
            Add(@"CollectionA\Vector\bin", "Vector.exe");
            Add(@"CollectionA\Nova");
            Add(@"CollectionA\Nova\bin\x64", "Nova.exe");
            Add(@"CollectionB\Atlas", "Atlas.exe");
            Add(@"CollectionA\Publisher\Sketch", "Sketch.exe");
            Add(@"CollectionA\Publisher\Paint", "Paint.exe");
            Add(@"CollectionA\Maintenance", "AcmeUpdater.exe", "AcmeSetup.exe", "AcmeUninstaller.exe");
            Add(@"CollectionA\Notes", "manual.exe.txt", "settings.json");
            Add(@"CollectionA\Empty");
            Add(@"CollectionA\Archive\OldTool", "OldTool.exe");

            var scanner = new FileSystemScanner(new Config(), new AppLibrary());
            string[] roots = [PathAt("CollectionA"), PathAt("CollectionB"), PathAt(@"CollectionA\Publisher")];

            void Compare(string phase)
            {
                IEnumerable<string> Legacy() => scanner.ScanSource(roots, out _).Select(r => r.Evidence.Path);
                IEnumerable<string> Discovery() => roots.SelectMany(path => ApplicationDiscovery.Discover(path).Products.Keys);

                string FixtureType(string path)
                {
                    var relative = Path.GetRelativePath(root.FullName, path);
                    if (relative.Contains("Maintenance", StringComparison.OrdinalIgnoreCase))
                        return "Maintenance executables (legacy rules recognize installer/updater or execution evidence)";
                    if (relative.Contains("Notes", StringComparison.OrdinalIgnoreCase))
                        return "Documents (legacy configuration evidence)";
                    if (relative.Contains("Archive", StringComparison.OrdinalIgnoreCase))
                        return "Archive (legacy traversal reaches an unrelated executable)";
                    if (relative.Contains("bin", StringComparison.OrdinalIgnoreCase))
                        return "Executable directories (legacy traversal treats a child as a candidate)";
                    if (relative.Contains("Publisher", StringComparison.OrdinalIgnoreCase))
                        return "Publisher hierarchy (legacy traversal can report intermediate folders)";
                    return "Other directories (legacy rules accept broader evidence)";
                }

                void Measure(string name, Func<IEnumerable<string>> scan)
                {
                    var result = scan().ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var elapsed = new List<double>();
                    var allocated = new List<long>();
                    for (int i = 0; i < 5; i++)
                    {
                        var before = GC.GetAllocatedBytesForCurrentThread();
                        var start = Stopwatch.GetTimestamp();
                        var paths = scan().ToHashSet(StringComparer.OrdinalIgnoreCase);
                        elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        allocated.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                        Assert.True(result.SetEquals(paths));
                    }
                    output.WriteLine($"{phase} {name} | hits {result.Count(expected.Contains)} | extra {result.Except(expected, StringComparer.OrdinalIgnoreCase).Count()} | missed {expected.Except(result, StringComparer.OrdinalIgnoreCase).Count()} | median {elapsed.Order().ElementAt(2):F2} ms | {allocated.Order().ElementAt(2) / 1024} KiB");
                    foreach (var path in expected.Except(result, StringComparer.OrdinalIgnoreCase).Order())
                        output.WriteLine($"  Missed: {Path.GetRelativePath(root.FullName, path)}");
                    if (name == "Legacy")
                    {
                        foreach (var group in result.Except(expected, StringComparer.OrdinalIgnoreCase).GroupBy(FixtureType).OrderBy(g => g.Key))
                            output.WriteLine($"  {group.Key}: {string.Join(", ", group.Select(p => Path.GetRelativePath(root.FullName, p)).Order())}");
                    }
                    else
                    {
                        foreach (var path in result.Except(expected, StringComparer.OrdinalIgnoreCase).Order())
                            output.WriteLine($"  Extra: {Path.GetRelativePath(root.FullName, path)}");
                        var optionalNestedProducts = new[] { PathAt(@"CollectionA\Vector"), PathAt(@"CollectionA\Nova") };
                        var supported = expected.Except(optionalNestedProducts, StringComparer.OrdinalIgnoreCase);
                        Assert.True(supported.ToHashSet(StringComparer.OrdinalIgnoreCase)
                            .SetEquals(result.Except(optionalNestedProducts, StringComparer.OrdinalIgnoreCase)));
                        Assert.DoesNotContain(PathAt(@"CollectionA\Maintenance"), result);
                    }
                }

                Measure("Legacy", Legacy);
                Measure("Discovery", Discovery);
            }

            Compare("Initial");

            // Update the independent oracle when a product is renamed or moved.
            Directory.Move(PathAt(@"CollectionA\InkPad"), PathAt(@"CollectionA\InkStudio"));
            expected.Remove(PathAt(@"CollectionA\InkPad"));
            expected.Add(PathAt(@"CollectionA\InkStudio"));
            Directory.Move(PathAt(@"CollectionB\Atlas"), PathAt(@"CollectionA\Atlas"));
            expected.Remove(PathAt(@"CollectionB\Atlas"));
            expected.Add(PathAt(@"CollectionA\Atlas"));
            Compare("After rename and move");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void CompareFlatCollection()
    {
        var root = Directory.CreateTempSubdirectory("StrataFlatComparison-");
        try
        {
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, bool isProduct, params string[] files)
            {
                var folder = root.CreateSubdirectory(name);
                if (isProduct)
                    expected.Add(folder.FullName);
                foreach (var file in files)
                    File.WriteAllText(Path.Combine(folder.FullName, file), "");
            }

            for (int i = 0; i < 40; i++)
            {
                Add($"Orbit{i}", true, $"Orbit{i}.exe", "UnityPlayer.dll", "Updater.exe");
                Add($"Ink{i}", true, $"Ink{i}.exe", "settings.json");
                Add($"Tool{i}", true, $"Tool{i}.exe");
                Add($"Maintenance{i}", false, "setup.exe", "unins000.exe");
                Add($"Notes{i}", false, "manual.exe.txt", "settings.json");
                Add($"Empty{i}", false);
            }

            var scanner = new FileSystemScanner(new Config(), new AppLibrary());
            IEnumerable<string> Legacy() => scanner.ScanSource([root.FullName], out _).Select(r => r.Evidence.Path);
            IEnumerable<string> Discovery() => ApplicationDiscovery.Discover(root.FullName).Products.Keys;

            void Measure(string name, Func<IEnumerable<string>> scan)
            {
                var result = scan().ToHashSet(StringComparer.OrdinalIgnoreCase);
                var elapsed = new List<double>();
                var allocated = new List<long>();
                for (int i = 0; i < 5; i++)
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    var paths = scan().ToHashSet(StringComparer.OrdinalIgnoreCase);
                    elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    allocated.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                    Assert.True(result.SetEquals(paths));
                }
                output.WriteLine($"Flat {name} | hits {result.Count(expected.Contains)} | extra {result.Except(expected, StringComparer.OrdinalIgnoreCase).Count()} | missed {expected.Except(result, StringComparer.OrdinalIgnoreCase).Count()} | median {elapsed.Order().ElementAt(2):F2} ms | {allocated.Order().ElementAt(2) / 1024} KiB");
                if (name == "Legacy")
                {
                    foreach (var group in result.Except(expected, StringComparer.OrdinalIgnoreCase)
                        .GroupBy(path => Path.GetFileName(path).StartsWith("Notes", StringComparison.OrdinalIgnoreCase)
                            ? "Notes (configuration and executable substring evidence)"
                            : Path.GetFileName(path).StartsWith("Maintenance", StringComparison.OrdinalIgnoreCase)
                                ? "Maintenance (installer and executable evidence)"
                                : "Other legacy matches"))
                        output.WriteLine($"  {group.Key}: {group.Count()}");
                }
                if (name == "Discovery")
                    Assert.True(expected.SetEquals(result));
            }

            Measure("Legacy", Legacy);
            Measure("Discovery", Discovery);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

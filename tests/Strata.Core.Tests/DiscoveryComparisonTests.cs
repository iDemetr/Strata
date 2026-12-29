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
            IEnumerable<string> Legacy() => scanner.ScanSource([root.FullName], out _)
                .Select(r => r.Evidence.Path);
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
                output.WriteLine($"{name} · hits {result.Count(expected.Contains)} · extra {result.Except(expected).Count()} · missed {expected.Except(result).Count()} · median {elapsed.Order().ElementAt(2):F2} ms · {allocated.Order().ElementAt(2) / 1024} KiB");
            }

            Measure("Legacy", Legacy);
            Measure("Discovery", Discovery);
            Assert.True(expected.SetEquals(Discovery()));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

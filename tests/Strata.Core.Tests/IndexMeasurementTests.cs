using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CORE.Indexing;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

public sealed class IndexMeasurementTests(ITestOutputHelper output)
{
    private sealed class SyntheticSource(Dictionary<string, IReadOnlyList<IndexNode>> directories) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) =>
            directories.TryGetValue(path, out var children) ? children : throw new DirectoryNotFoundException();
    }

    [Fact]
    public void MeasureSyntheticTree()
    {
        // All paths are keys in a dictionary. No filesystem source is used.
        var root = Path.GetFullPath("fictional-index-benchmark");
        var directories = new Dictionary<string, IReadOnlyList<IndexNode>>(StringComparer.OrdinalIgnoreCase);
        var groups = Enumerable.Range(0, 120).Select(i => Path.Combine(root, $"group-{i:D3}")).ToArray();
        directories[root] = groups.Select(p => new IndexNode(p, true, null)).ToArray();
        var expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var group = 0; group < groups.Length; group++)
        {
            var nodes = new List<IndexNode>();
            for (var file = 0; file < 100; file++)
            {
                var path = Path.Combine(groups[group], $"asset-{group:D3}-{file:D3}.dat");
                nodes.Add(new(path, false, DateTimeOffset.UnixEpoch));
                expectedFiles.Add(path);
            }
            directories[groups[group]] = nodes;
        }
        var before = GC.GetTotalMemory(false);
        var clock = Stopwatch.StartNew();
        var index = PathIndex.Build([root], new SyntheticSource(directories), now: DateTimeOffset.UnixEpoch);
        clock.Stop();
        var buildMs = clock.Elapsed.TotalMilliseconds;
        var afterBuild = GC.GetTotalMemory(false);
        var actualFiles = index.Entries.Where(e => !e.IsDirectory).Select(e => e.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(expectedFiles.SetEquals(actualFiles));
        Assert.Equal(expectedFiles.Count, actualFiles.Count);
        Assert.Empty(index.Issues);
        var times = new double[30];
        for (var i = 0; i < times.Length; i++)
        {
            clock.Restart();
            var results = PathIndex.Search(index, "asset-042-", IndexSearchMode.Name);
            clock.Stop();
            times[i] = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(100, results.Length);
        }
        var afterQueries = GC.GetTotalMemory(false);
        using var fixture = new ConfinedFixture();
        var indexPath = fixture.FileAt("index.json");
        PathIndex.Save(indexPath, index);
        var bytes = new FileInfo(indexPath).Length;
        var afterSerialization = GC.GetTotalMemory(false);
        Array.Sort(times);
        output.WriteLine($"Files={actualFiles.Count}; directories={groups.Length}; coverage={actualFiles.Intersect(expectedFiles, StringComparer.OrdinalIgnoreCase).Count()}/{expectedFiles.Count}");
        output.WriteLine($"Build={buildMs:F2} ms; query median={(times[14] + times[15]) / 2:F2} ms; query p95={times[28]:F2} ms; JSON={bytes} bytes");
        output.WriteLine($"Managed heap samples: before={before}; built={afterBuild}; queried={afterQueries}; serialized={afterSerialization}; sampled peak={new[] { before, afterBuild, afterQueries, afterSerialization }.Max()} bytes");
    }
}

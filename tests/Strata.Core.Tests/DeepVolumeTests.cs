using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.History;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DeepVolumeTests
{
    private sealed class Volumes(params string[] roots) : IVolumeRootSource
    {
        public string[] GetRoots() => roots;
    }

    private sealed class Source(Dictionary<string, List<IndexNode>> directories, string denied) : IPathIndexSource
    {
        public readonly List<string> Reads = [];
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            Reads.Add(path);
            if (string.Equals(path, denied, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException();
            return directories.TryGetValue(path, out var nodes) ? nodes : throw new DirectoryNotFoundException();
        }
    }

    [Fact]
    public void DeepDisconnectedVolumesFlowThroughStorageAndReview()
    {
        // Drive letters are fictional dictionary keys. No filesystem source is used.
        const string q = @"Q:\";
        const string r = @"R:\";
        var directories = new Dictionary<string, List<IndexNode>>(StringComparer.OrdinalIgnoreCase)
        {
            [q] = [], [r] = []
        };
        void AddDirectory(string parent, string child)
        {
            directories[parent].Add(new(child, true, null));
            directories.Add(child, []);
        }
        void AddFile(string parent, string name, long size) =>
            directories[parent].Add(new(Path.Combine(parent, name), false, DateTimeOffset.UnixEpoch, SizeBytes: size));

        var deep = Path.Combine(q, "Unusual");
        AddDirectory(q, deep);
        for (var n = 0; n < 14; n++)
        {
            var next = Path.Combine(deep, $"layer-{n:D2}");
            AddDirectory(deep, next);
            deep = next;
        }
        for (var n = 0; n < 10_000; n++) AddFile(deep, $"run-{n:D5}.log", 10_000_000);
        AddFile(deep, "slot.sav", 200);
        AddFile(deep, "document.docx", 300);
        AddFile(deep, "editor.exe", 10);
        var ordinary = Path.Combine(q, "ordinary");
        AddDirectory(q, ordinary);
        AddFile(ordinary, "plain.bin", 700);
        var denied = Path.Combine(q, "denied");
        AddDirectory(q, denied);
        var redirect = Path.Combine(q, "redirect");
        directories[q].Add(new(redirect, true, null, IsRedirect: true));
        AddFile(r, "old.log", 123);

        var source = new Source(directories, denied);
        var now = DateTimeOffset.UnixEpoch;
        var first = PathIndex.BuildAllVolumes(new Volumes(q, r), source, now: now);
        Assert.True(first.AllVolumes);
        Assert.Contains(first.Issues, i => i.Path == denied && i.Reason == "AccessDenied");
        Assert.Contains(first.Issues, i => i.Path == redirect && i.Reason == "RedirectSkipped");
        Assert.DoesNotContain(redirect, source.Reads);
        Assert.Equal(10_005, first.Entries.Count(e => !e.IsDirectory));

        var id = Guid.NewGuid().ToString("N");
        var observation = new InstallationObservation(id, "Editor", "Application", [deep], [])
        {
            CatalogId = id, PhysicalPath = deep, MainExecutable = Path.Combine(deep, "editor.exe")
        };
        var map = StorageMap.Build(first);
        Assert.Equal(100_000_001_333L, map.TotalKnownBytes);
        Assert.Equal(10_001, map.CandidateFiles);
        Assert.Equal(100_000_000_123L, map.CandidateTotals.Single(c => c.Kind == "Log").FreshKnownBytes);
        Assert.Null(map.SafeRemovalBytes);
        Assert.DoesNotContain(map.Candidates, c => c.Path.EndsWith(".sav") || c.Path.EndsWith(".docx"));
        var review = DirectoryReview.Build(first, [observation], now);
        Assert.Contains(review.Directories, d => d.Path == deep && d.Reasons.Contains("InstallationScope"));
        Assert.Contains(review.Directories, d => d.Path == ordinary && d.Reasons.Contains("Unknown"));
        Assert.Contains(review.Directories, d => d.Path == denied && d.Reasons.Contains("CoverageIssue"));

        var secondSource = new Source(directories, denied);
        var disconnected = PathIndex.BuildAllVolumes(new Volumes(q), secondSource, first, now.AddMinutes(1));
        Assert.DoesNotContain(r, secondSource.Reads);
        Assert.Contains(disconnected.Issues, i => i.Path == r && i.Reason == "VolumeUnavailable");
        Assert.True(disconnected.Entries.Single(e => e.Path == Path.Combine(r, "old.log")).Stale);
        var staleMap = StorageMap.Build(disconnected);
        Assert.Equal(123, staleMap.StaleKnownBytes);
        Assert.Equal(100_000_001_333L, staleMap.TotalKnownBytes);
        Assert.Equal(123, staleMap.CandidateTotals.Single(c => c.Kind == "Log").StaleKnownBytes);
        Assert.Equal(100_000_000_000L,
            staleMap.Directories.Single(d => d.Path == q).CandidateKnownBytes);
        var staleReview = DirectoryReview.Build(disconnected, [observation], now);
        Assert.Contains(staleReview.Directories, d => d.Path == r && d.Stale && d.Reasons.Contains("CoverageIssue"));
        Assert.Contains(staleReview.Directories, d => d.Path == deep && !d.Stale);

        var reconnected = PathIndex.BuildAllVolumes(new Volumes(q, r), new Source(directories, denied),
            disconnected, now.AddMinutes(2));
        Assert.False(reconnected.Entries.Single(e => e.Path == Path.Combine(r, "old.log")).Stale);
        Assert.Equal(0, StorageMap.Build(reconnected).StaleKnownBytes);
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CORE.Indexing;
using CORE.History;
using CORE.Library;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

public sealed class StorageMapTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly string Root = @"Q:\Fiction\Unusual\Collection";

    private sealed class Volumes(params string[] roots) : IVolumeRootSource
    {
        public string[] GetRoots() => roots;
    }

    private sealed class Source(Dictionary<string, IndexNode[]> listings) : IPathIndexSource
    {
        public readonly List<string> Reads = [];
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            Reads.Add(path);
            return listings.TryGetValue(path, out var nodes) ? nodes : throw new DirectoryNotFoundException();
        }
    }

    [Fact]
    public void AllVolumesRetainsMissingRootsAndDoesNotDuplicateOverlappingRoots()
    {
        var other = @"R:\Fiction";
        var nested = Path.Combine(Root, "nested");
        var file = Path.Combine(nested, "file.dat");
        var otherFile = Path.Combine(other, "old.log");
        var listings = new Dictionary<string, IndexNode[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Root] = [new(nested, true, null)],
            [nested] = [new(file, false, Now, SizeBytes: 42)],
            [other] = [new(otherFile, false, Now, SizeBytes: 50)]
        };
        var first = PathIndex.BuildAllVolumes(new Volumes(Root, nested, other), new Source(listings), now: Now);
        Assert.True(first.AllVolumes);
        Assert.Equal(first.Entries.Length, first.Entries.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var source = new Source(listings);
        var second = PathIndex.BuildAllVolumes(new Volumes(Root, nested), source, first, Now.AddMinutes(1));
        Assert.Contains(other, second.Roots);
        Assert.Contains(second.Issues, i => i.Path == other && i.Reason == "VolumeUnavailable");
        Assert.True(second.Entries.Single(e => e.Path == otherFile).Stale);
        Assert.Equal(50L, second.Entries.Single(e => e.Path == otherFile).SizeBytes);
        Assert.DoesNotContain(other, source.Reads);
        Assert.False(second.Entries.Single(e => e.Path == file).Stale);
        var third = PathIndex.BuildAllVolumes(new Volumes(Root, nested, other), new Source(listings), second, Now.AddMinutes(2));
        Assert.False(third.Entries.Single(e => e.Path == otherFile).Stale);
        Assert.Empty(third.Issues);
    }

    [Fact]
    public void DeepLargeLogsRollUpLogicalBytesWithoutPersonalOrMisleadingCandidates()
    {
        var deep = Path.Combine(Root, "odd-name", "level-two", "level-three", "Logs");
        var entries = Enumerable.Range(0, 10000).Select(i =>
            new IndexEntry(Path.Combine(deep, $"run-{i:D5}.log"), false, Now, Now, false, 10_000_000)).ToList();
        var cache = Path.Combine(Root, "odd-name", "Cache");
        var save = Path.Combine(cache, "slot.sav");
        var document = Path.Combine(cache, "notes.docx");
        var misleading = Path.Combine(Root, "catalog.dat");
        var temporary = Path.Combine(cache, "unknown.tmp");
        var stale = Path.Combine(deep, "run.log.1");
        var staleUnknown = Path.Combine(cache, "unknown-cache");
        entries.AddRange([
            new(save, false, Now, Now, false, 1000),
            new(document, false, Now, Now, false, 1000),
            new(misleading, false, Now, Now, false, 1000),
            new(temporary, false, Now, Now, false),
            new(stale, false, Now, Now, true, 500),
            new(staleUnknown, false, Now, Now, true)
        ]);
        var index = new PathIndexDocument(1, [Root], entries.ToArray(), [], Now);
        var clock = Stopwatch.StartNew();
        var report = StorageMap.Build(index);
        clock.Stop();
        Assert.Equal(100_000_003_500L, report.TotalKnownBytes);
        Assert.Equal(100_000_003_000L, report.FreshKnownBytes);
        Assert.Equal(500L, report.StaleKnownBytes);
        Assert.Equal(1, report.UnknownSizeFiles);
        Assert.Equal(1, report.StaleUnknownSizeFiles);
        Assert.Null(report.SafeRemovalBytes);
        Assert.Equal(100_000_000_000L, report.CandidateTotals.Single(c => c.Kind == "Log").FreshKnownBytes);
        Assert.Equal(500L, report.CandidateTotals.Single(c => c.Kind == "Log").StaleKnownBytes);
        var root = report.Directories.Single(d => d.Path == Root);
        Assert.Equal(100_000_000_000L, root.CandidateKnownBytes);
        Assert.Equal(500L, root.StaleCandidateKnownBytes);
        Assert.Equal(1, root.CandidateUnknownSizeFiles);
        Assert.Equal(1, root.StaleCandidateUnknownSizeFiles);
        var small = StorageMap.Build(index with { Entries = entries.Skip(10000).ToArray() });
        Assert.DoesNotContain(small.Candidates, c => c.Path == save || c.Path == document || c.Path == misleading);
        Assert.Contains(small.Candidates, c => c.Path == temporary);
        var scoped = StorageMap.Build(index, deep);
        Assert.True(scoped.CoveredByRoot);
        Assert.Equal(100_000_000_500L, scoped.TotalKnownBytes);
        Assert.False(StorageMap.Build(index, @"S:\Other").CoveredByRoot);
        output.WriteLine($"Files={entries.Count}; logical known bytes={report.TotalKnownBytes}; map={clock.Elapsed.TotalMilliseconds:F2} ms.");
    }

    [Fact]
    public void NegativeSizesAndDirectorySizesAreRejectedByIndexBuild()
    {
        var file = Path.Combine(Root, "bad");
        var source = new Source(new() { [Root] = [new(file, false, Now, SizeBytes: -1)] });
        var result = PathIndex.Build([Root], source, now: Now);
        Assert.Contains(result.Issues, i => i.Path == Root && i.Reason == "ReadFailed");
        Assert.DoesNotContain(result.Entries, e => e.Path == file);
    }

    [Fact]
    public void ApplicationScopesDeduplicateWithinCopiesAndSeparateSharedBytes()
    {
        var a = Path.Combine(Root, "A");
        var b = Path.Combine(Root, "B");
        var shared = Path.Combine(Root, "Shared");
        var nested = Path.Combine(a, "Settings");
        var uncovered = @"S:\Other\Data";
        var index = new PathIndexDocument(1, [Root], [
            new(a, true, null, Now, false),
            new(b, true, null, Now, false),
            new(nested, true, null, Now, false),
            new(shared, true, null, Now, false),
            new(Path.Combine(a, "a.exe"), false, Now, Now, false, 20),
            new(Path.Combine(nested, "config.ini"), false, Now, Now, false, 30),
            new(Path.Combine(b, "b.exe"), false, Now, Now, false, 40),
            new(Path.Combine(shared, "trace.log"), false, Now, Now, true, 10)
        ], [new(shared, "AccessDenied")], Now);
        var first = new InstallationObservation("a", "A", "Application", [a], [new("a.exe", 20, Now.UtcTicks)])
        {
            PhysicalPath = a, MainExecutable = Path.Combine(a, "a.exe"), CatalogId = "a",
            Folders = [new(nested, "Settings"), new(shared, "Shared")]
        };
        var second = new InstallationObservation("b", "B", "Application", [b], [new("b.exe", 40, Now.UtcTicks)])
        {
            PhysicalPath = b, MainExecutable = Path.Combine(b, "b.exe"), CatalogId = "b",
            Folders = [new(shared, "Shared"), new(uncovered, "Data")]
        };
        var tentative = new InstallationObservation("c", "C", "Application", [nested], []) { PhysicalPath = nested };
        var report = ApplicationStorage.Build(index, new(Now, [first, second, tentative]));
        var rowA = report.Applications.Single(r => r.Id == "a");
        var rowB = report.Applications.Single(r => r.Id == "b");
        Assert.Equal(3, rowA.Total.Files);
        Assert.Equal(50L, rowA.Total.FreshKnownBytes);
        Assert.Equal(0L, rowA.Shared.FreshKnownBytes);
        Assert.Equal(10L, rowA.Shared.StaleKnownBytes);
        Assert.Equal(2, rowB.Total.Files);
        Assert.Equal(10L, rowB.Shared.StaleKnownBytes);
        Assert.Contains(uncovered, rowB.UncoveredScopes);
        Assert.Contains(uncovered, rowB.UnverifiedScopes);
        Assert.True(rowB.BindingUncertain);
        Assert.Contains(rowA.Issues, i => i.Path == shared);
        Assert.True(report.Applications.Single(r => r.Id == "c").IdentityUncertain);
        Assert.True(report.Applications.Single(r => r.Id == "c").BindingUncertain);
        Assert.Equal(0, report.Applications.Single(r => r.Id == "c").Total.Files);
        Assert.Null(report.SafeRemovalBytes);
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CORE.Indexing;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

public sealed class IndexSimulationTests(ITestOutputHelper output)
{
    private sealed class ModelSource(Dictionary<string, IReadOnlyList<IndexNode>> dirs,
        HashSet<string>? unavailable = null) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (unavailable?.Contains(path) == true) throw new DriveNotFoundException();
            return dirs.TryGetValue(path, out var children) ? children : throw new DirectoryNotFoundException();
        }
    }

    [Fact]
    public void SyntheticChangesMatchIndependentModelAfterMissedEventsAndReconnect()
    {
        var root = Path.GetFullPath("fictional-simulation");
        var groups = Enumerable.Range(0, 120).Select(i => Path.Combine(root, $"group-{i:D3}")).ToArray();
        var model = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
            for (var n = 0; n < 100; n++) model.Add(Path.Combine(group, $"asset-{n:D3}.dat"), n + 1);
        var epoch = DateTimeOffset.UnixEpoch;

        ModelSource Source(HashSet<string>? offline = null)
        {
            var directories = new Dictionary<string, IReadOnlyList<IndexNode>>(StringComparer.OrdinalIgnoreCase)
            {
                [root] = groups.Select(g => new IndexNode(g, true, null)).ToArray()
            };
            foreach (var group in groups)
                directories[group] = model.Where(p => string.Equals(Path.GetDirectoryName(p.Key), group,
                        StringComparison.OrdinalIgnoreCase))
                    .Select(p => new IndexNode(p.Key, false, epoch, SizeBytes: p.Value)).ToArray();
            return new(directories, offline);
        }

        static void AssertMatches(PathIndexDocument index, Dictionary<string, long> expected)
        {
            var files = index.Entries.Where(e => !e.IsDirectory).ToDictionary(e => e.Path, e => e.SizeBytes,
                StringComparer.OrdinalIgnoreCase);
            Assert.Equal(expected.Count, files.Count);
            foreach (var (path, size) in expected)
            {
                Assert.True(files.TryGetValue(path, out var actual), path);
                Assert.Equal(size, actual);
            }
        }

        var index = PathIndex.Build([root], Source(), now: epoch);
        AssertMatches(index, model);
        var changes = new List<IndexChange>();
        foreach (var group in groups)
        {
            for (var n = 0; n < 10; n++)
            {
                var path = Path.Combine(group, $"asset-{n:D3}.dat");
                model[path] += 1000;
                changes.Add(new(IndexChangeKind.Modify, path, new(path, false, epoch, SizeBytes: model[path])));
            }
            for (var n = 10; n < 20; n++)
            {
                var path = Path.Combine(group, $"asset-{n:D3}.dat");
                var next = Path.Combine(group, $"ASSET-{n:D3}.DAT");
                var size = model[path];
                model.Remove(path);
                model.Add(next, size);
                changes.Add(new(IndexChangeKind.Move, path, Destination: next));
            }
            for (var n = 20; n < 30; n++)
            {
                var path = Path.Combine(group, $"asset-{n:D3}.dat");
                model.Remove(path);
                changes.Add(new(IndexChangeKind.Delete, path));
                var created = Path.Combine(group, $"new-{n:D3}.dat");
                model.Add(created, n);
                changes.Add(new(IndexChangeKind.Create, created, new(created, false, epoch, SizeBytes: n)));
            }
        }
        var clock = Stopwatch.StartNew();
        index = PathIndex.Apply(index, changes, epoch.AddMinutes(1));
        clock.Stop();
        AssertMatches(index, model);
        output.WriteLine($"Files={model.Count}; changes={changes.Count}; apply={clock.Elapsed.TotalMilliseconds:F2} ms");

        // A missed event on an unavailable subtree must remain stale until a successful refresh.
        var offlineGroup = groups[0];
        index = PathIndex.Apply(index, [new(IndexChangeKind.Offline, offlineGroup)], epoch.AddMinutes(2));
        var removed = Path.Combine(offlineGroup, "asset-000.dat");
        model.Remove(removed);
        var added = Path.Combine(offlineGroup, "missed.dat");
        model.Add(added, 42);
        index = PathIndex.Build([root], Source(new(StringComparer.OrdinalIgnoreCase) { offlineGroup }),
            index, epoch.AddMinutes(3));
        Assert.Contains(index.Issues, i => i.Path == offlineGroup && i.Reason == "VolumeUnavailable");
        Assert.True(index.Entries.Single(e => e.Path == removed).Stale);
        Assert.DoesNotContain(index.Entries, e => e.Path == added);
        Assert.Throws<InvalidOperationException>(() => PathIndex.Apply(index,
            [new(IndexChangeKind.Delete, removed)], epoch.AddMinutes(4)));

        index = PathIndex.Build([root], Source(), index, epoch.AddMinutes(5));
        Assert.Empty(index.Issues);
        Assert.DoesNotContain(index.Entries, e => e.Stale);
        AssertMatches(index, model);
    }

    [Fact]
    public void RejectsIncompleteSubtreesAndPreservesInputOnFailedBatch()
    {
        var root = Path.GetFullPath("fictional-tree");
        var folder = Path.Combine(root, "folder");
        var file = Path.Combine(folder, "file");
        var dirs = new Dictionary<string, IReadOnlyList<IndexNode>>(StringComparer.OrdinalIgnoreCase)
        {
            [root] = [new(folder, true, null)],
            [folder] = [new(file, false, null, SizeBytes: 1)]
        };
        var index = PathIndex.Build([root, folder], new ModelSource(dirs), now: DateTimeOffset.UnixEpoch);
        Assert.Throws<InvalidOperationException>(() => PathIndex.Apply(index,
            [new(IndexChangeKind.Delete, folder)], DateTimeOffset.UnixEpoch));
        Assert.Throws<ArgumentException>(() => PathIndex.Apply(index,
            [new(IndexChangeKind.Create, Path.Combine(root, "new"), new(Path.Combine(root, "new"), false, null)),
             new(IndexChangeKind.Create, Path.Combine(root, "bad"), new(Path.Combine(root, "bad"), false, null, true))],
            DateTimeOffset.UnixEpoch));
        Assert.DoesNotContain(index.Entries, e => e.Path == Path.Combine(root, "new"));
        Assert.Throws<InvalidOperationException>(() => PathIndex.Apply(index,
            [new(IndexChangeKind.Move, folder, Destination: Path.Combine(root, "other"))], DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void DirectoryMoveRebasesDescendantsWithoutChangingTheirObservationTime()
    {
        var root = Path.GetFullPath("fictional-tree");
        var old = Path.Combine(root, "folder");
        var target = Path.Combine(root, "renamed");
        var child = Path.Combine(old, "file");
        var dirs = new Dictionary<string, IReadOnlyList<IndexNode>>(StringComparer.OrdinalIgnoreCase)
        {
            [root] = [new(old, true, null)],
            [old] = [new(child, false, null, SizeBytes: 15)]
        };
        var initial = PathIndex.Build([root], new ModelSource(dirs), now: DateTimeOffset.UnixEpoch);
        var moved = PathIndex.Apply(initial, [new(IndexChangeKind.Move, old, Destination: target)],
            DateTimeOffset.UnixEpoch.AddMinutes(1));
        var descendant = moved.Entries.Single(e => e.Path == Path.Combine(target, "file"));
        Assert.Equal(15, descendant.SizeBytes);
        Assert.Equal(DateTimeOffset.UnixEpoch, descendant.LastSeenUtc);
        Assert.DoesNotContain(moved.Entries, e => e.Path == child);
        Assert.Contains(initial.Entries, e => e.Path == child);
    }

    [Fact]
    public void MissingEventKindDoesNotOverwriteTheSavedIndex()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("fictional");
        var indexPath = fixture.FileAt("index.json");
        var eventsPath = fixture.FileAt("events.json");
        var source = new ModelSource(new(StringComparer.OrdinalIgnoreCase) { [root] = [] });
        var index = PathIndex.Build([root], source, now: DateTimeOffset.UnixEpoch);
        PathIndex.Save(indexPath, index);
        var before = File.ReadAllBytes(indexPath);
        var path = Path.Combine(root, "new");
        var json = JsonSerializer.Serialize(new[] { new { path, node = new { path, isDirectory = false } } });
        fixture.Write("events.json", Encoding.UTF8.GetBytes(json));
        Assert.Throws<InvalidDataException>(() => PathIndex.ApplyFile(indexPath, eventsPath));
        Assert.Equal(before, File.ReadAllBytes(indexPath));
    }

    [Fact]
    public void ExplicitlyEmptyDirectoryAcceptsChildEvents()
    {
        var root = Path.GetFullPath("fictional-tree");
        var folder = Path.Combine(root, "new");
        var child = Path.Combine(folder, "file");
        var initial = PathIndex.Build([root], new ModelSource(new(StringComparer.OrdinalIgnoreCase) { [root] = [] }),
            now: DateTimeOffset.UnixEpoch);
        var createFolder = new IndexChange(IndexChangeKind.Create, folder, new(folder, true, null));
        var createFile = new IndexChange(IndexChangeKind.Create, child, new(child, false, null, SizeBytes: 2));
        Assert.Throws<InvalidOperationException>(() => PathIndex.Apply(initial, [createFolder, createFile],
            DateTimeOffset.UnixEpoch));
        var result = PathIndex.Apply(initial, [createFolder with { EmptyDirectory = true }, createFile],
            DateTimeOffset.UnixEpoch);
        Assert.Contains(result.Entries, e => e.Path == child && e.SizeBytes == 2);
        Assert.Empty(result.Issues);
        Assert.DoesNotContain(initial.Entries, e => e.Path == folder);
    }
}

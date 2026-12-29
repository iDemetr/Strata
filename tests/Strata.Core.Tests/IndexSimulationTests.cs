using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CORE.Indexing;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

public sealed class IndexSimulationTests(ITestOutputHelper output)
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly string Root = @"Q:\Fiction\Apps";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    // This model is the independent source of truth. No path is opened.
    private sealed class Model : IPathIndexSource
    {
        public readonly Dictionary<string, IndexNode> Nodes = new(Paths);
        public readonly HashSet<string> Offline = new(Paths);
        private Dictionary<string, IndexNode[]> children = new(Paths);

        public Model(int groups, int files)
        {
            Nodes.Add(Root, new(Root, true, null));
            for (var group = 0; group < groups; group++)
            {
                var dir = Path.Combine(Root, $"group-{group:D3}");
                Nodes.Add(dir, new(dir, true, null));
                for (var file = 0; file < files; file++)
                {
                    var path = Path.Combine(dir, $"file-{file:D3}.dat");
                    Nodes.Add(path, new(path, false, Epoch));
                }
            }
        }

        public void Prepare() => children = Nodes.Values.Where(n => !Paths.Equals(n.Path, Root))
            .GroupBy(n => Path.GetDirectoryName(n.Path)!, Paths)
            .ToDictionary(g => g.Key, g => g.ToArray(), Paths);

        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (Offline.Contains(path)) throw new IOException("Simulated unavailable directory.");
            if (!Nodes.TryGetValue(path, out var node) || !node.IsDirectory)
                throw new DirectoryNotFoundException();
            return children.GetValueOrDefault(path) ?? [];
        }

        public void Put(string path, DateTimeOffset modified) => Nodes[path] = new(path, false, modified);

        public void Remove(string path)
        {
            foreach (var key in Nodes.Keys.Where(p => p == path || p.StartsWith(path + Path.DirectorySeparatorChar,
                         StringComparison.OrdinalIgnoreCase)).ToArray())
                Nodes.Remove(key);
        }

        public void Move(string from, string to)
        {
            var moved = Nodes.Values.Where(n => n.Path == from ||
                n.Path.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var node in moved) Nodes.Remove(node.Path);
            foreach (var node in moved)
            {
                var relative = Path.GetRelativePath(from, node.Path);
                var target = relative == "." ? to : Path.Combine(to, relative);
                Nodes.Add(target, node with { Path = target });
            }
        }
    }

    private enum EventKind { Put, Move, Delete }
    private sealed record Change(EventKind Kind, string Path, DateTimeOffset At, string? Destination = null,
        DateTimeOffset? Modified = null);

    // Test-only incremental cache. Production has no event API or active watcher.
    private static void Apply(Dictionary<string, IndexEntry> cache, Change change)
    {
        if (change.Kind == EventKind.Put)
        {
            cache[change.Path] = new(change.Path, false, change.Modified, change.At, false);
            return;
        }
        var keys = cache.Keys.Where(p => Paths.Equals(p, change.Path) ||
            p.StartsWith(change.Path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var key in keys)
        {
            var old = cache[key];
            cache.Remove(key);
            if (change.Kind == EventKind.Move)
            {
                var target = change.Destination! + key[change.Path.Length..];
                cache.Add(target, old with { Path = target, LastSeenUtc = change.At, Stale = false });
            }
        }
    }

    private static Dictionary<string, IndexEntry> Cache(PathIndexDocument document) =>
        document.Entries.ToDictionary(e => e.Path, Paths);

    private static void AssertMatches(Model model, Dictionary<string, IndexEntry> cache)
    {
        Assert.Equal(model.Nodes.Count, cache.Count);
        foreach (var (path, node) in model.Nodes)
        {
            Assert.True(cache.TryGetValue(path, out var entry), $"Missing {path}");
            Assert.Equal(node.IsDirectory, entry!.IsDirectory);
            Assert.Equal(node.LastWriteUtc, entry.LastWriteUtc);
            Assert.False(entry.Stale);
        }
    }

    [Fact]
    public void IncrementalEventsAndRestartReconcileAgainstIndependentSource()
    {
        var model = new Model(100, 120);
        model.Prepare();
        var initial = PathIndex.Build([Root], model, now: Epoch);
        var cache = Cache(initial);
        AssertMatches(model, cache);
        var created = Path.Combine(Root, "group-000", "new.dat");
        var renamed = Path.Combine(Root, "group-000", "renamed.dat");
        var group = Path.Combine(Root, "group-001");
        var movedGroup = Path.Combine(Root, "moved-group");
        var deleted = Path.Combine(Root, "group-002", "file-000.dat");
        var modified = Path.Combine(Root, "group-003", "file-000.dat");

        model.Put(created, Epoch.AddMinutes(1));
        Apply(cache, new(EventKind.Put, created, Epoch.AddMinutes(1), Modified: Epoch.AddMinutes(1)));
        AssertMatches(model, cache);
        model.Put(modified, Epoch.AddMinutes(2));
        Apply(cache, new(EventKind.Put, modified, Epoch.AddMinutes(2), Modified: Epoch.AddMinutes(2)));
        Assert.Equal(Epoch.AddMinutes(2), cache[modified].LastSeenUtc);
        AssertMatches(model, cache);
        model.Move(created, renamed);
        Apply(cache, new(EventKind.Move, created, Epoch.AddMinutes(3), renamed));
        Assert.False(cache.ContainsKey(created));
        AssertMatches(model, cache);
        model.Move(group, movedGroup);
        Apply(cache, new(EventKind.Move, group, Epoch.AddMinutes(4), movedGroup));
        Assert.False(cache.ContainsKey(group));
        AssertMatches(model, cache);
        model.Remove(deleted);
        Apply(cache, new(EventKind.Delete, deleted, Epoch.AddMinutes(5)));
        AssertMatches(model, cache);

        // A missing event leaves the cache incorrect until a complete refresh.
        var lost = Path.Combine(Root, "group-004", "lost.dat");
        model.Put(lost, Epoch.AddMinutes(6));
        Assert.False(cache.ContainsKey(lost));
        var offline = Path.Combine(Root, "group-005");
        var offlineFile = Path.Combine(offline, "file-000.dat");
        model.Offline.Add(offline);
        model.Remove(offlineFile);
        model.Prepare();
        var prior = initial with { Entries = cache.Values.ToArray() };
        var partial = PathIndex.Build([Root], model, prior, Epoch.AddMinutes(7));
        var partialCache = Cache(partial);
        Assert.True(partialCache.ContainsKey(lost));
        Assert.True(partialCache[offlineFile].Stale);
        Assert.Equal(Epoch, partialCache[offlineFile].LastSeenUtc);
        Assert.Contains(partial.Issues, i => i.Path == offline && i.Reason == "ReadFailed");
        Assert.Equal(partial.Entries.Length, partialCache.Count);

        // Recreate the cache from the saved document in memory, then reconnect.
        model.Offline.Remove(offline);
        model.Prepare();
        var restarted = partial with { Entries = partial.Entries.ToArray() };
        var reconciled = PathIndex.Build([Root], model, restarted, Epoch.AddMinutes(8));
        var final = Cache(reconciled);
        Assert.Empty(reconciled.Issues);
        Assert.False(final.ContainsKey(offlineFile));
        AssertMatches(model, final);
        Assert.Equal(Epoch.AddMinutes(8), final[lost].LastSeenUtc);
        output.WriteLine($"Reconciled {final.Count} entries after create, modify, rename, subtree move, delete, lost event and offline/reconnect.");
    }

    [Fact]
    public void MeasureTestOnlyIncrementalDictionaryCost()
    {
        var model = new Model(100, 120);
        model.Prepare();
        var initial = PathIndex.Build([Root], model, now: Epoch);
        var cache = Cache(initial);
        var events = Enumerable.Range(0, 2000).Select(i =>
        {
            var path = Path.Combine(Root, $"group-{i / 120:D3}", $"file-{i % 120:D3}.dat");
            var time = Epoch.AddMinutes(i + 1);
            model.Put(path, time);
            return new Change(EventKind.Put, path, time, Modified: time);
        }).ToArray();
        var clock = Stopwatch.StartNew();
        foreach (var change in events) Apply(cache, change);
        clock.Stop();
        var updateMs = clock.Elapsed.TotalMilliseconds;
        AssertMatches(model, cache);

        var from = Path.Combine(Root, "group-099");
        var to = Path.Combine(Root, "moved-group");
        model.Move(from, to);
        clock.Restart();
        Apply(cache, new(EventKind.Move, from, Epoch.AddDays(2), to));
        clock.Stop();
        AssertMatches(model, cache);
        output.WriteLine($"Entries={cache.Count}; puts={events.Length}; total put time={updateMs:F2} ms; " +
                         $"mean={updateMs / events.Length:F4} ms; subtree move={clock.Elapsed.TotalMilliseconds:F2} ms.");
        output.WriteLine("Timings cover a test-only dictionary, not a production event processor.");
    }
}

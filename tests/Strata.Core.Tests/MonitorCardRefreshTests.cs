using CORE.Indexing;
using CORE.Plugins.Library;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorCardRefreshTests
{
    // The source lists only explicitly registered fictional fixture paths. No watcher runs.
    private sealed class FixtureSource(ConfinedFixture fixture, string root) : IMonitorSource
    {
        private readonly List<IndexNode> nodes = [];
        private Action<MonitorHint>? notify;

        public void Add(string relative, bool directory)
        {
            var path = fixture.PathFor(relative);
            if (directory)
                nodes.Add(new(path, true, Directory.GetLastWriteTimeUtc(path)));
            else
            {
                var file = new FileInfo(path);
                nodes.Add(new(path, false, file.LastWriteTimeUtc, SizeBytes: file.Length));
            }
        }

        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> callback)
        {
            Assert.Equal(new[] { root }, roots);
            notify = callback;
            return [new(root, "Watching")];
        }

        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (path != root && !nodes.Any(n => n.IsDirectory && n.Path == path))
                throw new DirectoryNotFoundException();
            return nodes.Where(n => Path.GetDirectoryName(n.Path) == path).ToArray();
        }

        public void Created(string path) => notify!(new(path, IndexChangeKind.Create));
        public void Dispose() { }
    }

    [Fact]
    public void NewShortcutCorroboratesOnlyItsExactExecutableAfterReload()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var first = fixture.DirectoryAt("apps/Orbit");
        fixture.DirectoryAt("apps/Copy");
        var second = fixture.DirectoryAt("apps/Copy/Orbit");
        fixture.Write("apps/Orbit/Orbit.exe", "fictional first"u8.ToArray());
        fixture.Write("apps/Copy/Orbit/Orbit.exe", "fictional second"u8.ToArray());
        var source = new FixtureSource(fixture, root);
        source.Add("apps/Orbit", true);
        source.Add("apps/Copy", true);
        source.Add("apps/Copy/Orbit", true);
        source.Add("apps/Orbit/Orbit.exe", false);
        source.Add("apps/Copy/Orbit/Orbit.exe", false);
        var database = fixture.FileAt("index.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        PathIndex.WriteDatabase(database, PathIndex.Build([root], source, now: now), null);

        IndexMetadata ReadConfined(PathIndexDocument index, IndexEntry entry)
        {
            var relative = Path.GetRelativePath(fixture.Root, entry.Path);
            Assert.Equal(entry.Path, fixture.PathFor(relative));
            return PathIndex.MonitorReadMetadata(index, entry);
        }

        using var monitor = new IndexMonitor(database, source, ReadConfined);
        monitor.Tick(now.AddSeconds(1));
        fixture.Write("apps/Start.lnk", ShortcutReaderTests.Relative(@"Orbit\Orbit.exe", "--ignored"));
        source.Add("apps/Start.lnk", false);
        var link = fixture.PathFor("apps/Start.lnk");
        source.Created(link);
        monitor.Tick(now.AddSeconds(2));

        var saved = PathIndex.Load(database);
        var target = fixture.PathFor("apps/Orbit/Orbit.exe");
        Assert.Equal(target, Assert.Single(saved.Entries, e => e.Path == link).Metadata?.ShortcutTarget);
        var instances = IndexedCards.Build(saved).Cards.SelectMany(c => c.Instances).ToArray();
        var firstExe = Assert.Single(Assert.Single(instances, i => i.Path == first).Executables);
        var secondExe = Assert.Single(Assert.Single(instances, i => i.Path == second).Executables);
        Assert.Equal(target, firstExe.Path);
        Assert.Contains("Shortcut references this path: " + link, firstExe.Evidence);
        Assert.DoesNotContain("Shortcut references this path: " + link, secondExe.Evidence);
    }
}

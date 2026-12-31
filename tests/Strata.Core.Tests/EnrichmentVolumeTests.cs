using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class EnrichmentVolumeTests
{
    private sealed class Volumes(string mount) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
            new([new("fictional-volume", [mount])], []);
    }

    private sealed class Listings(string root, string link, DateTimeOffset written, long size) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => path == root
            ? [new(link, false, written, SizeBytes: size)]
            : throw new UnauthorizedAccessException();
    }

    private static (string Database, string Mount, string Link) Create(ConfinedFixture fixture,
        bool staleAncestor = false, bool offline = false)
    {
        var mount = fixture.DirectoryAt("apps");
        var bytes = ShortcutReaderTests.Relative(@"Editor\Editor.exe");
        fixture.Write("apps/Start.lnk", bytes);
        var link = fixture.PathFor("apps/Start.lnk");
        var written = new DateTimeOffset(File.GetLastWriteTimeUtc(link));
        var index = PathIndex.BuildAllVolumes(new Volumes(mount), new Listings(mount, link, written, bytes.Length));
        if (staleAncestor)
            index = index with { Entries = index.Entries.Select(e => e.Path == mount ? e with { Stale = true } : e).ToArray() };
        if (offline)
            index = index with
            {
                Topology = index.Topology! with
                {
                    Volumes = index.Topology!.Volumes.Select(v => v with { Available = false }).ToArray()
                }
            };
        var database = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(database, index, null);
        return (database, mount, link);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RemappedMountLeavesDatabaseUnchanged(int failedProbe)
    {
        using var fixture = new ConfinedFixture();
        var (database, mount, link) = Create(fixture);
        var before = File.ReadAllBytes(database);
        var probes = 0;
        bool Matches(string actualMount, string identity)
        {
            Assert.Equal(mount, actualMount);
            Assert.Equal("fictional-volume", identity);
            return ++probes != failedProbe;
        }

        Assert.Throws<IOException>(() => PathIndex.EnrichFiles(database, [link], Matches));
        Assert.Equal(failedProbe, probes);
        Assert.Equal(before, File.ReadAllBytes(database));
    }

    [Fact]
    public void StableMountStoresShortcutEvidence()
    {
        using var fixture = new ConfinedFixture();
        var (database, mount, link) = Create(fixture);
        var probes = 0;
        PathIndex.EnrichFiles(database, [link], (actualMount, identity) =>
        {
            Assert.Equal(mount, actualMount);
            Assert.Equal("fictional-volume", identity);
            probes++;
            return true;
        });
        Assert.Equal(2, probes);
        var saved = Assert.Single(PathIndex.Load(database).Entries, e => e.Path == link);
        Assert.Equal(Path.Combine(mount, "Editor", "Editor.exe"), saved.Metadata?.ShortcutTarget);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaleAncestorOrOfflineVolumeRejectsBeforeProbe(bool staleAncestor)
    {
        using var fixture = new ConfinedFixture();
        var (database, _, link) = Create(fixture, staleAncestor: staleAncestor, offline: !staleAncestor);
        var before = File.ReadAllBytes(database);
        var probes = 0;
        Assert.Throws<InvalidOperationException>(() => PathIndex.EnrichFiles(database, [link], (_, _) =>
        {
            probes++;
            return true;
        }));
        Assert.Equal(0, probes);
        Assert.Equal(before, File.ReadAllBytes(database));
    }
}

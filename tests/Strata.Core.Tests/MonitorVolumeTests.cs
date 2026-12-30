using CORE.Indexing;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorVolumeTests
{
    private sealed class ModelVolumes : IVolumeMonitorSource
    {
        public VolumeObservation[] Volumes = [new("first", [@"Q:\"])];
        public PathIndexDocument? Bound;
        public readonly Dictionary<string, IndexNode[]> Listings = new(StringComparer.OrdinalIgnoreCase);
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) => new(Volumes, []);
        public IPathIndexSource VerifiedSource(VolumeEnumeration observation) => new Verified(this, observation);
        private sealed class Verified(ModelVolumes model, VolumeEnumeration observation) : IPathIndexSource
        {
            public IReadOnlyList<IndexNode> ReadDirectory(string path)
            {
                if (!observation.Volumes.Any(v => v.Available && v.Mounts.Contains(path, StringComparer.OrdinalIgnoreCase)))
                    throw new DriveNotFoundException();
                return model.Listings.TryGetValue(path, out var nodes) ? nodes : [];
            }
        }
        public void Bind(PathIndexDocument header) => Bound = header;
        public IReadOnlyList<MonitorNotice> Connect(string[] roots, Action<MonitorHint> notify) =>
            roots.Select(r => new MonitorNotice(r, "Watching")).ToArray();
        public IReadOnlyList<IndexNode> ReadDirectory(string path)
        {
            if (Bound?.Topology is { } topology)
            {
                var old = topology.Volumes.FirstOrDefault(v => StringComparer.OrdinalIgnoreCase.Equals(v.Root, path));
                if (old == null || !Volumes.Any(v => v.Available && v.Identity == old.Identity &&
                    v.Mounts.Contains(path, StringComparer.OrdinalIgnoreCase))) throw new DriveNotFoundException();
            }
            return Listings.TryGetValue(path, out var nodes) ? nodes : [];
        }
        public void Dispose() { }
    }

    [Fact]
    public void AllVolumesAddsNewMountWithoutTransferringReusedDriveHistory()
    {
        using var fixture = new ConfinedFixture();
        var database = fixture.FileAt("volumes.sqlite");
        var now = DateTimeOffset.UtcNow.AddMinutes(-2);
        var source = new ModelVolumes();
        source.Listings[@"Q:\"] = [new(@"Q:\old.dat", false, now, SizeBytes: 4)];
        var index = PathIndex.BuildAllVolumes(source, source.VerifiedSource(source.Enumerate(now)), now: now);
        source.Bind(index);
        PathIndex.WriteDatabase(database, index, null);
        using var monitor = new IndexMonitor(database, source);
        monitor.Tick(now.AddSeconds(1));
        source.Volumes = [new("first", [@"Q:\"]), new("second", [@"R:\"])];
        source.Listings[@"R:\"] = [new(@"R:\new.dat", false, now, SizeBytes: 8)];
        monitor.Tick(now.AddSeconds(2));
        Assert.Contains(PathIndex.Load(database).Entries, e => e.Path == @"R:\new.dat");
        source.Volumes = [new("replacement", [@"Q:\"]), new("second", [@"R:\"])];
        source.Listings[@"Q:\"] = [new(@"Q:\replacement.dat", false, now, SizeBytes: 4)];
        monitor.Tick(now.AddSeconds(3));
        var preserved = PathIndex.Load(database);
        Assert.True(preserved.Entries.Single(e => e.Path == @"Q:\old.dat").Stale);
        Assert.DoesNotContain(preserved.Entries, e => e.Path == @"Q:\replacement.dat");
        Assert.Contains(preserved.MonitorGaps!, g => g.Reason == "TopologyUnresolved");
    }
}

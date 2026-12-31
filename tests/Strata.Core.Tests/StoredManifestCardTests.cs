using System.Text.Json;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Library;
using CORE.Plugins.Sources;
using Xunit;

namespace Strata.Core.Tests;

public sealed class StoredManifestCardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoredSteamClaimMatchesIndexedCardsAcrossMountAlias(bool staleSource)
    {
        using var fixture = new ConfinedFixture();
        const string root = @"R:\Fiction";
        const string alias = @"Q:\Fiction\Mounted";
        const string manifest = root + @"\steamapps\appmanifest_42.acf";
        const string game = root + @"\steamapps\common\Star";
        const string unrelated = root + @"\other\notes.txt";
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        IndexEntry Dir(string path) => new(path, true, null, time, false);
        IndexEntry FileEntry(string path, bool stale = false) => new(path, false, time, time, stale, 12);
        var index = new PathIndexDocument(1, [root],
        [
            Dir(root), Dir(root + @"\steamapps"), Dir(root + @"\steamapps\common"), Dir(game),
            FileEntry(game + @"\Star.exe"), FileEntry(manifest, staleSource),
            Dir(root + @"\other"), FileEntry(unrelated)
        ], [], time)
        {
            AllVolumes = true,
            Topology = new(time, [new("fiction", [root, alias], root, true, time, null)], [])
        };
        UnconventionalSource[] sources = [new(UnconventionalSourceKind.SteamManifest,
            alias + @"\steamapps\appmanifest_42.acf",
            """ "AppState" { "appid" "42" "name" "Star" "installdir" "Star" } """, time, time)];
        var db = fixture.FileAt("index.sqlite");
        var revision = Guid.NewGuid().ToString("N");
        var observation = new InventoryObservation(time, sources, [], [], revision);
        PathIndex.WriteDatabase(db, index, null, revision: revision, inventory: InventorySnapshot.Encode(observation));
        var modules = ModuleRegistry.CreateBundled();
        var expected = modules.BuildIndexedCards(PathIndex.Load(db), sources);
        var actual = modules.BuildStoredCards(db, sources);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        var replay = InventorySnapshot.Replay(db, modules);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(replay.Report));
        Assert.Equal(revision, replay.Observation.IndexRevision);
        Assert.Contains(InventorySnapshot.Read(db).Index.Entries, e => e.Path == unrelated);
        fixture.Write("other.json", InventorySnapshot.Encode(observation with { IndexRevision = Guid.NewGuid().ToString("N") }));
        Assert.Throws<InvalidDataException>(() => InventorySnapshot.Replay(db, modules, fixture.PathFor("other.json")));
        if (!staleSource)
        {
            var card = Assert.Single(actual.Cards, c => c.Kind == "GameCandidate" && c.Name == "Star");
            var instance = Assert.Single(card.Instances, i => i.Path == game);
            Assert.Contains(instance.Evidence, e => e.Source == sources[0].SourcePath);
        }
        else
        {
            Assert.DoesNotContain(actual.Cards, c => c.Kind == "GameCandidate" && c.Name == "Star");
        }
        Assert.DoesNotContain(IndexedCards.ReadCardEvidence(db, modules).Entries, e => e.Path == unrelated);
    }
}

using CORE.Backup;
using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class EntityBackupTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);

    private sealed class SketchDetector(string path) : StrataModule("sketch-detector", "Sketch detector",
        ModuleKind.Recognition, "Fictional resource selection"), IEntityDetector
    {
        public IEnumerable<EntityProposal> Detect(EntityGraph observations)
        {
            var file = observations.Nodes.Values.Single(n => n.Resource?.Location == path);
            yield return new("sketch", "example.sketch", "Sketches", [file.Id], path, "Fixture");
        }
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void UserDatasetSurvivesCatalogRemovalAndRestoresWithoutJournal()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("game");
        fixture.DirectoryAt("game/Cache");
        fixture.Write("game/game.exe", [1]);
        byte[] saveBytes = [2, 4, 6];
        fixture.Write("game/Cache/slot.sav", saveBytes);
        var game = fixture.PathFor("game");
        var exe = fixture.PathFor("game/game.exe");
        var cache = fixture.PathFor("game/Cache");
        var save = fixture.PathFor("game/Cache/slot.sav");
        var index = new PathIndexDocument(1, [game],
            [new(game, true, null, Time, false), new(exe, false, Time, Time, false, 1),
             new(cache, true, null, Time, false), new(save, false, Time, Time, false, 3)], [], Time);
        Assert.Null(index.Journal);
        var copy = new CatalogEntry(Guid.NewGuid(), game, exe, new string('A', 64),
            "Fiction Game", null, null, [], false, false);
        var folder = new SelectedLocation(Guid.NewGuid(), "Directory", cache);
        var file = new SelectedLocation(Guid.NewGuid(), "File", save);
        var set = new DataSet(Guid.NewGuid(), "Game saves", [folder.Id, file.Id], [copy.Id], Time);
        var selections = new UserSelections([folder, file], [set]);
        var evidence = new ProductDataEvidence([new("game", "fiction", exe, 1, Time)], [],
            [new("game", cache, ".sav", "Cache", "Manifest", Time)]);
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index, selections, new([], [copy]), evidence);
        var selection = graph.Select(set.EntityId);
        var saveItem = Assert.Single(selection.Items, n => n.Resource?.Location == save);
        Assert.Contains(saveItem.Facts, f => f.Property == "Role" && f.Value == "Save");
        Assert.Contains(saveItem.Facts, f => f.Property == "Role" && f.Value == "Cache");
        var archive = fixture.FileAt("snapshot.zip");
        var manifest = BackupArchive.Create(archive, selection);
        Assert.Single(manifest.Entries, e => !e.IsDirectory);

        File.WriteAllBytes(fixture.PathFor("game/Cache/slot.sav"), [7, 7, 7]);
        File.Delete(fixture.PathFor("game/Cache/slot.sav"));
        File.Delete(fixture.PathFor("game/game.exe"));
        Directory.Delete(fixture.PathFor("game/Cache"), false);
        Directory.Delete(fixture.PathFor("game"), false);
        var savedChoices = UserSelections.Parse(selections.Serialize());
        var absent = modules.BuildEntities(index with { Entries = [] }, savedChoices);
        Assert.Equal("Unresolved", absent.Nodes[$"copy:{copy.Id:N}"].Origin.Status);
        Assert.Contains(absent.Links, l => l.From == set.EntityId && l.Kind == Relation.Associated);
        Assert.Contains(absent.Select(set.EntityId).Items, n => n.Resource?.Location == save);

        Assert.Equal(manifest.SnapshotId, BackupArchive.Verify(archive).SnapshotId);
        var destination = fixture.DirectoryAt("restore");
        var preview = BackupArchive.Preview(archive, destination);
        BackupArchiveTests.RegisterRestorePaths(fixture, destination, preview.Select(i => i.Path));
        BackupArchive.Restore(archive, destination);
        var restored = Assert.Single(preview).Path;
        Assert.Equal(saveBytes, File.ReadAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, restored))));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void UnfamiliarDetectorCanSupplyARealArchive()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("sketch.bin", [4, 5]);
        var file = fixture.PathFor("sketch.bin");
        var index = new PathIndexDocument(1, [fixture.Root], [new(file, false, Time, Time, false, 2)], [], Time);
        var modules = ModuleRegistry.CreateBundled();
        modules.Register(new SketchDetector(file));
        var graph = modules.BuildEntities(index);
        var entity = Assert.Single(graph.Nodes.Values, n => n.TypeId == "example.sketch");
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, graph.Select(entity.Id));
        Assert.Single(BackupArchive.Verify(archive).Entries, e => !e.IsDirectory);
    }

    [Fact]
    public void StaleGapsUnsupportedAndChangedLiveKindsCannotPublish()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1]);
        fixture.DirectoryAt("directory");
        var file = fixture.PathFor("save.sav");
        var directory = fixture.PathFor("directory");
        var index = new PathIndexDocument(1, [fixture.Root], [new(file, false, Time, Time, false, 1)], [], Time);
        var location = new SelectedLocation(Guid.NewGuid(), "File", file);
        var set = new DataSet(Guid.NewGuid(), "Selected", [location.Id], [], Time);
        var modules = ModuleRegistry.CreateBundled();
        var archive = fixture.FileAt("snapshot.zip");
        ResourceSelection Select(PathIndexDocument snapshot, SelectedLocation selected) =>
            modules.BuildEntities(snapshot, new([selected], [set])).Select(set.EntityId);

        var stale = Select(index with { Entries = [index.Entries[0] with { Stale = true }] }, location);
        Assert.Throws<ArgumentException>(() => BackupArchive.Create(archive, stale));
        var gap = Select(index with { Issues = [new(file, "AccessDenied")] }, location);
        Assert.Throws<ArgumentException>(() => BackupArchive.Create(archive, gap));
        var unsupported = Select(index, location with { Kind = "future-stream", Location = "fiction:one" });
        Assert.Throws<ArgumentException>(() => BackupArchive.Create(archive, unsupported));
        var changed = Select(index with { Entries = [new(directory, false, Time, Time, false, 1)] },
            location with { Location = directory });
        Assert.ThrowsAny<IOException>(() => BackupArchive.Create(archive, changed));
        Assert.False(File.Exists(fixture.PathFor("snapshot.zip")));
    }
}
using System.Text.Json;
using CORE.History;
using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

// Only serialized fictional observations are used. No application directories are scanned.
public sealed class AddonPassportIntegrationTests
{
    [Fact]
    public void IndependentCopiesAndAddOnKindsRemainSeparate()
    {
        const string root = @"Q:\Fiction";
        var now = DateTimeOffset.UnixEpoch.AddDays(10);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        var copies = new[]
        {
            new CatalogEntry(first, root + @"\Game", "game.exe", new string('A', 64), "Game", null, null, [], false, false),
            new CatalogEntry(second, root + @"\Other", "game.exe", new string('A', 64), "Game", null, null, [], false, false),
            new CatalogEntry(third, root + @"\Editor", "editor.exe", new string('B', 64), "Editor", null, null, [], false, false)
        };
        var excluded = root + @"\Game\Mods\Fog\private";
        copies[0] = copies[0] with { Exclusions = [excluded] };
        var paths = copies.Select(c => Path.Combine(c.Path, c.Executable)).Concat(new[]
        {
            root + @"\Game\Mods\Fog\fog.pak", root + @"\Other\Mods\Fog\fog.pak",
            root + @"\Editor\Plugins\Tools\tools.dll",
            root + @"\Editor\Extensions\Tools\main.js",
            root + @"\Game\Saves\slot01.sav", excluded + @"\hidden.pak"
        }).ToArray();
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(p, false, now, now, false, 1)).ToArray(), [], now);
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index, catalog: new([], copies));
        var a = Assert.Single(AddonPassport.Project(graph, first));
        var b = Assert.Single(AddonPassport.Project(graph, second));
        Assert.NotEqual(a.EntityId, b.EntityId);
        Assert.Equal(first, Assert.Single(a.InstallationIds));
        var hidden = graph.Nodes.Values.Single(n => n.Resource?.Location == excluded + @"\hidden.pak");
        Assert.DoesNotContain(hidden.Id, a.FileIds);
        Assert.Throws<ArgumentException>(() => AddonPassport.ChooseFiles(graph, first, hidden.Id));
        Assert.Equal(second, Assert.Single(b.InstallationIds));
        Assert.Contains(AddonPassport.Project(graph, third), x => x.Kind == "Plugin");
        Assert.Contains(AddonPassport.Project(graph, third), x => x.Kind == "Extension");
        Assert.Contains(graph.Nodes.Values, x => x.TypeId == "GameProgress");
        modules.SetEnabled("game-progress", false);
        Assert.DoesNotContain(modules.BuildEntities(index, catalog: new([], copies)).Nodes.Values, x => x.TypeId == "GameProgress");
        var unrelated = graph.Nodes.Values.Single(n => n.Resource?.Location == paths[4]);
        Assert.Throws<ArgumentException>(() => AddonPassport.ChooseFiles(graph, first, unrelated.Id));
    }

    [Fact]
    public void SavedIndexAndPassportCommandsRespectExplicitChoices()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("collection");
        var host = Path.Combine(root, "Game");
        var exe = Path.Combine(host, "game.exe");
        var package = Path.Combine(host, "Mods", "Fog");
        var payload = Path.Combine(package, "fog.pak");
        var manifest = Path.Combine(package, "manifest.json");
        var save = Path.Combine(host, "Saves", "slot01.sav");
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var hash = new string('A', 64);
        var copy = new CatalogEntry(id, host, "game.exe", hash, "Game", null, null, [], false, false);
        fixture.Write("catalog.json", CatalogStore.Serialize(new CatalogStore.Document(1, [copy])));
        var index = new PathIndexDocument(1, [root], new[] { exe, payload, manifest, save }
            .Select(p => new IndexEntry(p, false, now, now, false, 12)).ToArray(), [], now);
        fixture.Write("index.json", JsonSerializer.SerializeToUtf8Bytes(new { Format = "Strata.PathIndex", Index = index }));
        var observation = new InstallationObservation(id.ToString("N"), "Game", "Game", [host], [])
        {
            CatalogId = id.ToString("N"), PhysicalPath = host, MainExecutable = exe,
            SelectedSha256 = hash, RegisteredEntryPoints = [exe]
        };
        var passport = new InstallationPassport(id, id.ToString("N"), id.ToString("N"), "Game", now, true,
            [new(now, host, null, [], [])], []);
        var history = new CollectionHistory.HistoryFile(1, root, [new(now, [host], [observation])])
        {
            CatalogPath = fixture.PathFor("catalog.json"), Passports = [passport]
        };
        fixture.Write("history.json", JsonSerializer.SerializeToUtf8Bytes(history));
        fixture.FileAt("history.json.lock");
        var hp = fixture.PathFor("history.json");
        var ip = fixture.PathFor("index.json");
        var cp = fixture.PathFor("catalog.json");
        string[] command = ["passport", "addons", hp, id.ToString(), ip, "--catalog", cp];
        var original = File.ReadAllBytes(hp);
        using var enabledOutput = new StringWriter();
        using var disabledOutput = new StringWriter();
        Assert.True(DiscoverDataCommands.Run(["index", "discover-data", ip, "--catalog", cp, "--files"], enabledOutput));
        Assert.True(DiscoverDataCommands.Run(["index", "discover-data", ip, "--catalog", cp, "--files", "--disable", "game-progress"], disabledOutput));
        using var enabled = JsonDocument.Parse(enabledOutput.ToString());
        using var disabled = JsonDocument.Parse(disabledOutput.ToString());
        static bool HasProgress(JsonDocument doc) => doc.RootElement.GetProperty("Files").EnumerateArray()
            .Any(f => f.GetProperty("Roles").EnumerateArray().Any(r => r.GetString() == "GameProgress"));
        Assert.True(HasProgress(enabled));
        Assert.False(HasProgress(disabled));
        var modules = ModuleRegistry.CreateBundled();
        modules.SetEnabled("game-mods", false);
        Assert.DoesNotContain(modules.BuildEntities(index, catalog: new([], [copy])).Nodes.Values, n => n.TypeId == "Mod");
        Assert.True(PassportCommands.Run(command));
        Assert.True(PassportCommands.Run([.. command, "--pick", payload]));
        Assert.Equal(original, File.ReadAllBytes(hp));
        Assert.False(File.Exists(fixture.PathFor(Path.GetRelativePath(fixture.Root, payload))));
        Assert.True(PassportCommands.Run([.. command, "--save-names", "--confirm"]));
        var saved = CollectionHistory.ShowPassport(hp, id);
        Assert.Equal("Fog", Assert.Single(Assert.Single(saved.AddonNameLists).Names).Name);
        Assert.True(PassportCommands.Run([.. command, "--disable", "game-mods"]));
        Assert.Equal("Fog", Assert.Single(Assert.Single(CollectionHistory.ShowPassport(hp, id).AddonNameLists).Names).Name);
        Assert.False(File.Exists(fixture.PathFor(Path.GetRelativePath(fixture.Root, payload))));
        // A later snapshot can lack the host while explicitly retained names remain readable.
        var stored = JsonSerializer.Deserialize<CollectionHistory.HistoryFile>(File.ReadAllBytes(fixture.PathFor("history.json")))!;
        stored.Snapshots.Add(new(now.AddSeconds(1), []));
        stored.Passports[0] = stored.Passports[0] with { InLatestSnapshot = false };
        File.WriteAllBytes(fixture.PathFor("history.json"), JsonSerializer.SerializeToUtf8Bytes(stored));
        fixture.PathFor("history.json");
        Assert.Equal("Fog", Assert.Single(Assert.Single(CollectionHistory.ShowPassport(hp, id).AddonNameLists).Names).Name);
        fixture.Write("later.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            Format = "Strata.PathIndex", Index = index with { Entries = [], RefreshedUtc = now.AddSeconds(1) }
        }));
        var later = fixture.PathFor("later.json");
        Assert.Throws<InvalidOperationException>(() => PassportCommands.Run(
            ["passport", "addons", hp, id.ToString(), later, "--catalog", cp, "--save-names", "--confirm"]));
        Assert.NotEmpty(File.ReadAllBytes(fixture.PathFor("index.json")));
        fixture.PathFor("history.json");
    }
}

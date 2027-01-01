using CORE.Entities;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using System.Text.Json;
using Xunit;

namespace Strata.Core.Tests;

public sealed class AddonPassportTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string Root = @"Q:\Fiction";
    private const string FilePath = Root + @"\Packages\Example\payload.pak";
    private const string OtherPath = Root + @"\Packages\Example\other.pak";
    private static readonly Guid First = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private sealed class Detector() : StrataModule("fiction-addons", "Fixture", ModuleKind.Recognition,
        "Fictional ambiguous add-on"), IEntityDetector
    {
        public IEnumerable<EntityProposal> Detect(EntityGraph graph)
        {
            var file = graph.Nodes.Values.Single(n => n.Resource?.Location == FilePath);
            var other = graph.Nodes.Values.Single(n => n.Resource?.Location == OtherPath);
            yield return new("example", "Mod", "Example", [file.Id, other.Id], Root, "Ambiguous fixture",
                ("AddOnName", "Example"))
            {
                Links = [new($"copy:{First:N}", Relation.Usage), new($"copy:{Second:N}", Relation.Usage)]
            };
        }
    }

    private static EntityGraph Graph(ModuleRegistry modules, bool stale = false)
    {
        var index = new PathIndexDocument(1, [Root],
            [new(Root, true, null, Time, false),
             new(Root + @"\game.exe", false, Time, Time, false, 1),
             new(FilePath, false, Time, Time, stale, 12),
             new(OtherPath, false, Time, Time, false, 9)], [], Time);
        var first = new CatalogEntry(First, Root, "game.exe", new string('A', 64),
            "Game", null, null, [], false, false);
        var second = first with { Id = Second, Path = @"R:\Fiction", Executable = "game.exe" };
        return modules.BuildEntities(index, catalog: new([], [first, second]));
    }

    [Fact]
    public void AmbiguousAddonsRemainSeparateFromExplicitFileSelection()
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.Register(new Detector());
        var graph = Graph(modules);
        var first = AddonPassport.Project(graph, First);
        var second = AddonPassport.Project(graph, Second);
        var addon = Assert.Single(first);
        Assert.Equal(addon.EntityId, Assert.Single(second).EntityId);
        Assert.Equal(2, addon.InstallationIds.Length);
        Assert.NotEmpty(addon.Evidence);
        var names = AddonPassport.CaptureNames(first);
        Assert.Equal("Example", Assert.Single(names).Name);
        Assert.Empty(AddonPassport.Project(graph, Guid.NewGuid()));
        var file = graph.Nodes.Values.Single(n => n.Resource?.Location == FilePath);
        var preview = AddonPassport.ChooseFiles(graph, First, file.Id);
        Assert.Equal(file.Id, Assert.Single(preview.Items).Id);
        Assert.True(preview.Protected);
        Assert.Throws<ArgumentException>(() => AddonPassport.ChooseFiles(graph, First));
        Assert.Throws<ArgumentException>(() => AddonPassport.ChooseFiles(graph, First, addon.EntityId));
        var stale = Graph(modules, true);
        Assert.True(AddonPassport.HostObserved(stale, First));
        var staleFile = stale.Nodes.Values.Single(n => n.Resource?.Location == FilePath);
        Assert.Throws<ArgumentException>(() => AddonPassport.ChooseFiles(stale, First, staleFile.Id));
        modules.SetEnabled("fiction-addons", false);
        Assert.Empty(AddonPassport.Project(Graph(modules), First));
        Assert.Equal("Example", Assert.Single(names).Name);
    }

    [Fact]
    public void CliNamesSurviveMissingHostAndFilePreviewDoesNotChangeHistory()
    {
        var passport = new InstallationPassport(First, First.ToString("N"), First.ToString("N"),
            "Game", Time, true, [], []);
        var history = new CollectionHistory.HistoryFile(1, Root, []) { Passports = [passport] };
        var access = new AddonPassportCommands.Access(
            (_, id) => history.Passports.Single(p => p.Id == id),
            (_, _, _, modules, _) =>
            {
                modules.Register(new Detector());
                return Graph(modules);
            },
            (_, id, graph, confirmed) =>
            {
                Assert.True(confirmed);
                CollectionHistory.RecordAddonNames(history, id, graph);
            });
        string[] command = ["passport", "addons", "history.json", First.ToString(), "index.db", "--catalog", "catalog.json"];
        var before = JsonSerializer.Serialize(history);
        using var output = new StringWriter();
        Assert.True(AddonPassportCommands.Run(command, access, output));
        using var json = JsonDocument.Parse(output.ToString());
        Assert.Equal("Example", json.RootElement[0].GetProperty("Name").GetString());
        Assert.True(json.RootElement[0].GetProperty("Ambiguous").GetBoolean());
        Assert.Equal(before, JsonSerializer.Serialize(history));
        using var preview = new StringWriter();
        Assert.True(AddonPassportCommands.Run([.. command, "--pick", FilePath], access, preview));
        using var selection = JsonDocument.Parse(preview.ToString());
        Assert.Equal(1, selection.RootElement.GetProperty("Items").GetArrayLength());
        Assert.Equal(First, selection.RootElement.GetProperty("InstallationId").GetGuid());
        var pickedAddon = selection.RootElement.GetProperty("Addons")[0];
        Assert.True(pickedAddon.GetProperty("Ambiguous").GetBoolean());
        Assert.Equal(new[] { First, Second }, pickedAddon.GetProperty("InstallationIds").EnumerateArray()
            .Select(x => x.GetGuid()).ToArray());
        Assert.True(pickedAddon.GetProperty("Evidence").GetArrayLength() > 0);
        var item = selection.RootElement.GetProperty("Items")[0];
        Assert.Equal(FilePath, item.GetProperty("Resource").GetProperty("Location").GetString());
        Assert.Equal(item.GetProperty("Id").GetString(), Assert.Single(pickedAddon.GetProperty("FileIds").EnumerateArray()).GetString());
        Assert.Equal(before, JsonSerializer.Serialize(history));
        Assert.Throws<ArgumentException>(() => AddonPassportCommands.Run([.. command, "--save-names"], access));
        Assert.Throws<ArgumentException>(() => AddonPassportCommands.Run(
            [.. command, "--save-names", "--confirm", "--pick", FilePath], access));
        Assert.True(AddonPassportCommands.Run([.. command, "--save-names", "--confirm"], access));
        history.Passports[0] = history.Passports[0] with { InLatestSnapshot = false };
        Assert.Throws<InvalidOperationException>(() => AddonPassportCommands.Run(
            [.. command, "--pick", FilePath], access));
        var restored = JsonSerializer.Deserialize<CollectionHistory.HistoryFile>(JsonSerializer.Serialize(history))!;
        var names = Assert.Single(Assert.Single(restored.Passports).AddonNameLists).Names;
        Assert.Equal("Example", Assert.Single(names).Name);
        Assert.True(names[0].Ambiguous);
        Assert.Throws<InvalidOperationException>(() => AddonPassportCommands.Run(
            [.. command, "--save-names", "--confirm"], access));
    }

    [Fact]
    public void HistoricalPassportRejectsPickBeforeReadingFreshGraph()
    {
        var passport = new InstallationPassport(First, First.ToString("N"), First.ToString("N"),
            "Game", Time, false, [], []);
        var access = new AddonPassportCommands.Access((_, _) => passport,
            (_, _, _, _, _) => throw new Exception("Graph must not be read."),
            (_, _, _, _) => throw new Exception("Names must not be saved."));
        Assert.Throws<InvalidOperationException>(() => AddonPassportCommands.Run(
            ["passport", "addons", "history.json", First.ToString(), "index.db", "--catalog", "catalog.json", "--pick", FilePath], access));
    }
}

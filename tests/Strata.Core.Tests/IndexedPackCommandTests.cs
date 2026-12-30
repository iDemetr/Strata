using System.Text;
using System.Text.Json;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedPackCommandTests
{
    private const string FirstPack = """
        {"id":"star-voyage","apiVersion":1,"rules":[
          {"id":"profiles","folder":"Profiles","file":"*.svx","role":"Saves","owner":"Star Voyage"}
        ]}
        """;
    private const string SecondPack = """
        {"id":"other","apiVersion":1,"rules":[
          {"id":"profiles","folder":"Profiles","file":"*.svx","role":"Logs","owner":"Other"}
        ]}
        """;

    private static void WritePack(ConfinedFixture fixture, string name, string json) =>
        fixture.Write(name, Encoding.UTF8.GetBytes(json));

    private static string[] HintSources(JsonElement report) => report.GetProperty("cards").EnumerateArray()
        .SelectMany(c => c.GetProperty("instances").EnumerateArray())
        .SelectMany(i => i.GetProperty("evidence").EnumerateArray())
        .Select(e => e.GetProperty("source").GetString()!)
        .Where(s => s is "star-voyage/profiles" or "other/profiles").Distinct().Order().ToArray();

    [Fact]
    public void PacksReachCardsInventoryAndReplayWithoutChangingStoredEvidence()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Profiles");
        fixture.Write("apps/Profiles/one.svx", "fictional save"u8.ToArray());
        WritePack(fixture, "first.json", FirstPack);
        WritePack(fixture, "second.json", SecondPack);
        var first = fixture.PathFor("first.json");
        var second = fixture.PathFor("second.json");
        var db = fixture.FileAt("index.sqlite");
        var observations = fixture.FileAt("observations.json");
        using var cancellation = new CancellationTokenSource();

        var inventory = IndexPluginOptions.Prepare(["index", "inventory", db, "--root", root,
            "--save-observations", "--observations", observations, "--pack", first, "--pack", second]);
        using var initial = new StringWriter();
        Assert.True(InventoryCommands.Run(inventory.Args, inventory.Modules, initial, cancellation.Token));
        using var initialJson = JsonDocument.Parse(initial.ToString());
        string[] both = ["other/profiles", "star-voyage/profiles"];
        Assert.Equal(both, HintSources(initialJson.RootElement.GetProperty("report")));

        var originalDb = File.ReadAllBytes(fixture.PathFor("index.sqlite"));
        var originalObservations = File.ReadAllBytes(fixture.PathFor("observations.json"));
        var cards = IndexPluginOptions.Prepare(["index", "cards", db, "--pack", first, "--pack", second]);
        using var cardsOutput = new StringWriter();
        Assert.True(IndexedCardCommands.Run(cards.Args, cards.Modules, cardsOutput));
        using var cardsJson = JsonDocument.Parse(cardsOutput.ToString());
        Assert.Equal(both, HintSources(cardsJson.RootElement));

        var replay = IndexPluginOptions.Prepare(["index", "inventory-report", db, observations,
            "--disable", "star-voyage", "--pack", first, "--pack", second]);
        using var replayOutput = new StringWriter();
        Assert.True(InventoryCommands.Run(replay.Args, replay.Modules, replayOutput, cancellation.Token));
        using var replayJson = JsonDocument.Parse(replayOutput.ToString());
        Assert.Equal(new[] { "other/profiles" }, HintSources(replayJson.RootElement.GetProperty("report")));
        Assert.Equal(originalDb, File.ReadAllBytes(fixture.PathFor("index.sqlite")));
        Assert.Equal(originalObservations, File.ReadAllBytes(fixture.PathFor("observations.json")));
        Assert.Equal("fictional save", File.ReadAllText(fixture.PathFor("apps/Profiles/one.svx")));
    }

    [Fact]
    public void DisableBeforePackIsAppliedAndInvocationsAreIndependent()
    {
        using var fixture = new ConfinedFixture();
        WritePack(fixture, "first.json", FirstPack);
        var pack = fixture.PathFor("first.json");
        var disabled = IndexPluginOptions.Prepare(["index", "cards", "unused", "--disable", "STAR-VOYAGE", "--pack", pack]);
        Assert.Equal(new[] { "index", "cards", "unused" }, disabled.Args);
        Assert.False(disabled.Modules.Inspect("star-voyage")!.Enabled);
        var independent = IndexPluginOptions.Prepare(["index", "cards", "unused", "--pack", pack]);
        Assert.True(independent.Modules.Inspect("star-voyage")!.Enabled);
        var empty = IndexPluginOptions.Prepare(["index", "cards", "unused"]);
        Assert.Null(empty.Modules.Inspect("star-voyage"));
    }

    [Fact]
    public void InvalidOptionsAndDuplicatePacksAreRejectedBeforeDispatch()
    {
        using var fixture = new ConfinedFixture();
        WritePack(fixture, "first.json", FirstPack);
        var pack = fixture.PathFor("first.json");
        Assert.Throws<ArgumentException>(() => IndexPluginOptions.Prepare(["index", "cards", "unused", "--pack"]));
        Assert.Throws<ArgumentException>(() => IndexPluginOptions.Prepare(["index", "cards", "unused", "--disable", "--pack", pack]));
        Assert.Throws<ArgumentException>(() => IndexPluginOptions.Prepare(["index", "inventory", "unused", "--root", "--pack", pack, "value"]));
        Assert.Throws<ArgumentException>(() => IndexPluginOptions.Prepare(["index", "cards", "unused", "--disable", "unknown-module"]));
        Assert.Throws<InvalidDataException>(() => IndexPluginOptions.Prepare(["index", "cards", "unused", "--pack", pack, "--pack", pack]));
        fixture.Write("oversized.json", new byte[1024 * 1024 + 1]);
        Assert.Throws<InvalidDataException>(() => IndexPluginOptions.Prepare(
            ["index", "cards", "unused", "--pack", fixture.PathFor("oversized.json")]));
        Assert.Throws<InvalidOperationException>(() => IndexPluginOptions.Prepare(["index", "cards", "unused", "--disable", "indexed-cards"]));
        Assert.Throws<InvalidOperationException>(() => IndexPluginOptions.Prepare(["index", "inventory", "unused", "--disable", "indexed-inventory"]));
        // Prepare only. A watch is never started.
        Assert.Throws<ArgumentException>(() => IndexPluginOptions.Prepare(["index", "watch", "unused", "--pack", pack]));
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InventoryVersionReplayTests
{
    [Fact]
    [Trait("Requirement", "COV-5")]
    public void ManifestVersionSurvivesCliExportAndReplay()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var folder = fixture.DirectoryAt("apps/Orbit");
        const string manifest = "<Package><Identity Name='Orbit' Publisher='Fiction' Version='1.2.3.4' " +
            "ProcessorArchitecture='private-architecture'/><Properties><DisplayName>private-marker</DisplayName></Properties></Package>";
        fixture.Write("apps/Orbit/AppxManifest.xml", Encoding.UTF8.GetBytes(manifest));
        var database = fixture.FileAt("index.sqlite");
        var observations = fixture.FileAt("observations.json");
        var modules = ModuleRegistry.CreateBundled();
        using var cancellation = new CancellationTokenSource();
        using var output = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", database, "--root", root,
            "--observations", observations], modules, output, cancellation.Token));

        var exported = File.ReadAllText(fixture.PathFor("observations.json"));
        Assert.DoesNotContain("private-marker", exported);
        Assert.DoesNotContain("private-architecture", exported);
        using var observation = JsonDocument.Parse(exported);
        var source = Assert.Single(observation.RootElement.GetProperty("sources").EnumerateArray());
        var identity = XElement.Parse(source.GetProperty("content").GetString()!).Element("Identity")!;
        Assert.Equal("1.2.3.4", (string?)identity.Attribute("Version"));
        Assert.Equal(3, identity.Attributes().Count());

        static JsonElement Instance(JsonDocument json, string path) =>
            json.RootElement.GetProperty("report").GetProperty("cards").EnumerateArray()
                .SelectMany(c => c.GetProperty("instances").EnumerateArray())
                .Single(i => i.GetProperty("path").GetString() == path);
        using var initial = JsonDocument.Parse(output.ToString());
        using var replayOutput = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", database, observations], modules, replayOutput));
        using var replay = JsonDocument.Parse(replayOutput.ToString());
        foreach (var json in new[] { initial, replay })
        {
            var version = Assert.Single(Instance(json, folder).GetProperty("sourceVersions").EnumerateArray());
            Assert.Equal("1.2.3.4", version.GetProperty("version").GetString());
            Assert.Equal(fixture.PathFor("apps/Orbit/AppxManifest.xml"), version.GetProperty("source").GetString());
        }

        // Keep the observation internally consistent while changing its index epoch.
        var wrong = JsonNode.Parse(exported)!;
        var epoch = observation.RootElement.GetProperty("indexUtc").GetDateTimeOffset().AddDays(-1);
        wrong["indexUtc"] = JsonValue.Create(epoch);
        foreach (var item in wrong["sources"]!.AsArray()) item!["observedUtc"] = JsonValue.Create(epoch);
        fixture.Write("wrong.json", Encoding.UTF8.GetBytes(wrong.ToJsonString()));
        using var rejectedOutput = new StringWriter();
        var error = Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", database, fixture.PathFor("wrong.json")], modules, rejectedOutput));
        Assert.Contains("do not match", error.Message);
        Assert.Empty(rejectedOutput.ToString());
    }
}

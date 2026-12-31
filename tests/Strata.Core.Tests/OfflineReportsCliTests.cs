using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class OfflineReportsCliTests
{
    [Fact]
    public void ReportsUseSavedObservationsWithoutChangingTheIndex()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("data");
        fixture.DirectoryAt("apps");
        fixture.Write("data/slot.sav", Encoding.UTF8.GetBytes("fictional"));
        fixture.Write("apps/InkPad.exe", Encoding.UTF8.GetBytes("fictional exe"));
        var data = fixture.PathFor("data");
        var save = fixture.PathFor("data/slot.sav");
        var exe = fixture.PathFor("apps/InkPad.exe");
        var indexPath = fixture.FileAt("index.sqlite");
        var index = PathIndex.Refresh(indexPath, [data, fixture.PathFor("apps")]);
        var time = index.RefreshedUtc;
        var executable = index.Entries.Single(e => e.Path == exe);
        fixture.Write("evidence.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            installations = new[] { new { id = "inkpad-1", productId = "inkpad", executable = exe,
                sizeBytes = executable.SizeBytes, lastWriteUtc = executable.LastWriteUtc } },
            links = new[] { new { path = save, installationId = "inkpad-1", kind = "Usage",
                source = "UserAssertion", observedUtc = time, scope = data, status = "Asserted" } }
        }));
        fixture.Write("observations.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            throughUtc = time.AddDays(2),
            observations = new[] { new { scope = data, sourceId = "fictional-volume",
                observedUtc = time.AddDays(1), kind = "unavailable" } }
        }));
        var original = File.ReadAllBytes(indexPath);
        Assert.True(IndexCommands.Run(["index", "recommendations", indexPath, data]));
        Assert.Throws<System.ArgumentException>(() =>
            IndexCommands.Run(["index", "recommendations", indexPath, "relative"]));
        Assert.Equal(original, File.ReadAllBytes(indexPath));
        Assert.True(IndexCommands.Run(["index", "data", indexPath, save, fixture.PathFor("evidence.json")]));
        Assert.True(IndexCommands.Run(["index", "continuity", indexPath, data, fixture.PathFor("observations.json")]));
        var evidence = JsonSerializer.Deserialize<ProductDataEvidence>(
            File.ReadAllBytes(fixture.PathFor("evidence.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var product = ProductData.Query(indexPath, save, evidence);
        Assert.True(product.Indexed);
        Assert.Single(product.Usage);
        Assert.Empty(product.Ownership);
        Assert.True(product.PersonalProtection);
        Assert.Equal("None", product.ActionAuthorization);
        var replay = PathIndex.ReplayContinuity(index, data,
            [new(data, "fictional-volume", time.AddDays(1), ContinuityKind.Unavailable)], time.AddDays(2));
        Assert.Equal("Unavailable", Assert.Single(replay.Scopes).Availability);
        Assert.NotEmpty(replay.Gaps);
        Assert.All(replay.Projection.Entries.Where(e => e.Path.StartsWith(data, System.StringComparison.OrdinalIgnoreCase)),
            e => Assert.True(e.Stale));
        Assert.Equal(original, File.ReadAllBytes(indexPath));

        var created = fixture.PathFor("data/new.xyz");
        fixture.Write("replay.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            throughUtc = time.AddDays(2),
            observations = new object[]
            {
                new { scope = data, sourceId = "fictional-volume", observedUtc = time.AddDays(1),
                    kind = "listing", entries = new[] { new { path = data, isDirectory = true } } },
                new { scope = data, sourceId = "fictional-volume", observedUtc = time.AddDays(2),
                    sinceUtc = time.AddDays(1), kind = "changesCollected",
                    changes = new[] { new { kind = "create", path = created,
                        node = new { path = created, isDirectory = false, sizeBytes = 7 } } } }
            }
        }));
        using var output = new StringWriter();
        Assert.True(ContinuityCommands.Run(["index", "continuity", indexPath, data, fixture.PathFor("replay.json")], output));
        using var json = JsonDocument.Parse(output.ToString());
        var projection = json.RootElement.GetProperty("Projection");
        Assert.False(projection.TryGetProperty("Roots", out _));
        Assert.False(projection.TryGetProperty("Topology", out _));
        Assert.DoesNotContain(JsonSerializer.Serialize(fixture.PathFor("apps"))[1..^1], output.ToString());
        Assert.Contains(projection.GetProperty("Entries").EnumerateArray(),
            entry => entry.GetProperty("Path").GetString() == created);
        Assert.Equal(JsonValueKind.Null, projection.GetProperty("Journal").ValueKind);
        Assert.Equal(original, File.ReadAllBytes(indexPath));
    }

    [Theory]
    [InlineData("data")]
    [InlineData("continuity")]
    [InlineData("recommendations")]
    public void MissingArgumentsAreRejected(string command)
    {
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", command]));
    }
}

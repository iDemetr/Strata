using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Sources;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InventorySnapshotTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StorageUpdatesInvalidateOnlyAfterSuccess(bool checkpoint)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/AppxManifest.xml", "<Package><Identity Name='Orbit'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        using var cancellation = new CancellationTokenSource();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--save-observations"],
            ModuleRegistry.CreateBundled(), TextWriter.Null, cancellation.Token));
        var snapshot = InventorySnapshot.Read(db);
        var scope = PathIndex.MonitorScope(snapshot.Index);
        var now = DateTimeOffset.UtcNow;
        if (checkpoint)
        {
            Assert.Throws<IOException>(() => PathIndex.MonitorCheckpoint(db, [], now, "wrong scope"));
            Assert.Equal(snapshot.Observation.IndexRevision, InventorySnapshot.Read(db).Observation.IndexRevision);
            PathIndex.MonitorCheckpoint(db, [], now, scope);
        }
        else
        {
            var file = Path.Combine(root, "fiction.txt");
            IndexChange[] changes = [new(IndexChangeKind.Create, file, new(file, false, null))];
            Assert.Throws<IOException>(() => PathIndex.ApplyDatabase(db, changes, now, "wrong revision"));
            Assert.Equal(snapshot.Observation.IndexRevision, InventorySnapshot.Read(db).Observation.IndexRevision);
            PathIndex.ApplyDatabase(db, changes, now, snapshot.Observation.IndexRevision);
        }
        Assert.Throws<InvalidDataException>(() => InventorySnapshot.Read(db));
    }

    [Theory]
    [InlineData("UPDATE Inventory SET Payload = X'7B'")]
    [InlineData("UPDATE Inventory SET Revision = 'invalid'")]
    [InlineData("ALTER TABLE Inventory ADD COLUMN Unexpected TEXT")]
    public void CorruptInventoryIsRejected(string mutation)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/AppxManifest.xml", "<Package><Identity Name='Orbit'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        using var cancellation = new CancellationTokenSource();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--save-observations"],
            ModuleRegistry.CreateBundled(), TextWriter.Null, cancellation.Token));
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = fixture.PathFor("index.sqlite"), Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            connection.CreateCollation("STRATA_PATH", StringComparer.OrdinalIgnoreCase.Compare);
            using var command = connection.CreateCommand();
            command.CommandText = mutation;
            command.ExecuteNonQuery();
        }
        Assert.Throws<InvalidDataException>(() => InventorySnapshot.Read(db));
    }

    [Fact]
    public void EmbeddedAndExportedObservationsReplayWithoutReadingProgramPaths()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var folder = fixture.DirectoryAt("apps/Orbit");
        fixture.Write("apps/Orbit/AppxManifest.xml", Encoding.UTF8.GetBytes(
            "<Package><Identity Name='Orbit' Publisher='Fiction' Version='1.2.3.4'/>" +
            "<Properties><DisplayName>private-marker</DisplayName></Properties></Package>"));
        var db = fixture.FileAt("index.sqlite");
        var exported = fixture.FileAt("observations.json");
        var modules = ModuleRegistry.CreateBundled();
        using var cancellation = new CancellationTokenSource();
        using var initial = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root,
            "--save-observations", "--observations", exported], modules, initial, cancellation.Token));

        var json = File.ReadAllText(fixture.PathFor("observations.json"));
        Assert.DoesNotContain("private-marker", json);
        using var export = JsonDocument.Parse(json);
        var revision = export.RootElement.GetProperty("indexRevision").GetString();
        Assert.True(Guid.TryParseExact(revision, "N", out _));
        Assert.Single(export.RootElement.GetProperty("sources").EnumerateArray());

        // Move only the registered fictional directory. Replay must use saved evidence.
        fixture.MoveDirectory("apps/Orbit", "apps/Moved");
        using var embedded = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db], modules, embedded));
        using var external = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db, exported], modules, external));
        Assert.Equal(initial.ToString(), embedded.ToString());
        Assert.Equal(initial.ToString(), external.ToString());
        using var report = JsonDocument.Parse(embedded.ToString());
        var instance = report.RootElement.GetProperty("report").GetProperty("cards").EnumerateArray()
            .SelectMany(c => c.GetProperty("instances").EnumerateArray())
            .Single(i => i.GetProperty("path").GetString() == folder);
        Assert.Equal("1.2.3.4", Assert.Single(instance.GetProperty("sourceVersions").EnumerateArray())
            .GetProperty("version").GetString());
    }

    [Fact]
    public void ReplayRequiresMatchingRevisionAndRefreshWithoutSavingClearsSnapshot()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/AppxManifest.xml", "<Package><Identity Name='Orbit'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        var exported = fixture.FileAt("observations.json");
        var modules = ModuleRegistry.CreateBundled();
        using var cancellation = new CancellationTokenSource();
        using var output = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root,
            "--save-observations", "--observations", exported], modules, output, cancellation.Token));
        var original = File.ReadAllText(fixture.PathFor("observations.json"));
        var originalNode = JsonNode.Parse(original)!;
        var oldRevision = originalNode["indexRevision"]!.GetValue<string>();

        void Reject(string name, JsonNode node)
        {
            fixture.Write(name, Encoding.UTF8.GetBytes(node.ToJsonString()));
            using var rejected = new StringWriter();
            Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
                ["index", "inventory-report", db, fixture.PathFor(name)], modules, rejected));
            Assert.Empty(rejected.ToString());
        }

        var wrong = JsonNode.Parse(original)!;
        wrong["indexRevision"] = Guid.NewGuid().ToString("N");
        Reject("wrong.json", wrong);
        var missing = JsonNode.Parse(original)!;
        missing.AsObject().Remove("indexRevision");
        Reject("missing.json", missing);

        // Saving the same document creates a new revision without changing its epoch.
        var index = PathIndex.Load(db);
        PathIndex.Save(db, index);
        Assert.Equal(index.RefreshedUtc, PathIndex.Load(db).RefreshedUtc);
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", db, exported], modules, output));
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", db], modules, output));

        var second = fixture.FileAt("second.json");
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root,
            "--save-observations", "--observations", second], modules, output, cancellation.Token));
        var fresh = JsonNode.Parse(File.ReadAllText(fixture.PathFor("second.json")))!;
        Assert.NotEqual(oldRevision, fresh["indexRevision"]!.GetValue<string>());
        // Keep the new epoch and source timestamps while substituting the old revision.
        fresh["indexRevision"] = oldRevision;
        Reject("stale.json", fresh);
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root], modules, output, cancellation.Token));
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", db], modules, output));
    }

    [Fact]
    public void ExistingIndexCanOptInAndCancellationPreservesSavedSnapshot()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        fixture.Write("apps/AppxManifest.xml", "<Package><Identity Name='Orbit'/></Package>"u8.ToArray());
        var db = fixture.FileAt("index.sqlite");
        var modules = ModuleRegistry.CreateBundled();
        PathIndex.Refresh(db, [root]);
        using var output = new StringWriter();
        Assert.Throws<InvalidDataException>(() => InventoryCommands.Run(
            ["index", "inventory-report", db], modules, output));
        using var active = new CancellationTokenSource();
        Assert.True(InventoryCommands.Run(["index", "inventory", db, "--root", root, "--save-observations"],
            modules, output, active.Token));
        using var before = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db], modules, before));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => InventoryCommands.Run(
            ["index", "inventory", db, "--root", root, "--save-observations"], modules, output, canceled.Token));
        using var after = new StringWriter();
        Assert.True(InventoryCommands.Run(["index", "inventory-report", db], modules, after));
        Assert.Equal(before.ToString(), after.ToString());
    }
}

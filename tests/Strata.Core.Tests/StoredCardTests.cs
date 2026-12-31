using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Library;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Strata.Core.Tests;

public sealed class StoredCardTests
{
    [Fact]
    public void DiscardedRowsStillRequireValidData()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("Fiction");
        var time = DateTimeOffset.UnixEpoch;
        var unrelated = new IndexEntry(Path.Combine(root, "notes.txt"), false, time, time, false, 12);
        PathIndex.WriteDatabase(db, new PathIndexDocument(1, [root], [unrelated], [], time), null);
        var modules = ModuleRegistry.CreateBundled();
        Assert.Empty(IndexedCards.ReadCardEvidence(db, modules).Entries);
        Assert.Single(PathIndex.Load(db).Entries);

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = fixture.PathFor("index.sqlite"), Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            connection.Open();
            connection.CreateCollation("STRATA_PATH", StringComparer.OrdinalIgnoreCase.Compare);
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Entries SET SizeBytes = -1";
            Assert.Equal(1, command.ExecuteNonQuery());
        }
        Assert.Throws<InvalidDataException>(() => modules.BuildStoredCards(db));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoredCardsMatchMaterializedReport(bool staleParent)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.PathFor("Fiction");
        var time = DateTimeOffset.UnixEpoch.AddDays(20);
        string P(params string[] parts) => Path.Combine([root, .. parts]);
        IndexEntry Dir(params string[] parts) => new(P(parts), true, null, time, false);
        IndexEntry FileEntry(string path, bool stale = false) => new(path, false, time, time, stale, 12);
        var exe = P("Editor", "Editor.exe");
        var entries = new IndexEntry[]
        {
            Dir(), Dir("Editor"), FileEntry(exe) with
            {
                Metadata = new(new ExecutableMetadata("Fiction Editor", "Fiction", "Editor.exe", "1.0", "1.0"), null, null)
            },
            FileEntry(P("Editor", "Editor.exe.config")),
            FileEntry(P("Editor", "unrelated.txt")),
            FileEntry(P("Launcher.cfg"), staleParent),
            Dir("Profiles"), FileEntry(P("Profiles", "one.svx")),
            Dir("Extensions"), Dir("Extensions", "Addon"),
            FileEntry(P("Extensions", "Addon", "extension.vsixmanifest")),
            FileEntry(P("Extensions", "Addon", "addon.dll")),
            Dir("Incomplete"), FileEntry(P("Incomplete", "extension.vsixmanifest")),
            Dir("Package"), FileEntry(P("Package", "AppxManifest.xml")),
            FileEntry(P("Package", "AppxBlockMap.xml")),
            FileEntry(P("bundle.zip")), FileEntry(P("bundle.nupkg")),
            FileEntry(P("shortcut.lnk")) with { Metadata = new(null, exe, null) },
            FileEntry(P("stale.exe"), true),
            Dir("Unrelated"), FileEntry(P("Unrelated", "notes.txt"))
        };
        var document = new PathIndexDocument(1, [root], entries, [], time);
        var db = fixture.FileAt("index.sqlite");
        PathIndex.WriteDatabase(db, document, null);
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack("""
            {"id":"star-voyage","apiVersion":1,"rules":[
              {"id":"profiles","folder":"Profiles","file":"*.svx","parentFile":"Launcher.cfg","role":"Saves","owner":"Star Voyage"}
            ]}
            """);

        var expected = modules.BuildIndexedCards(PathIndex.Load(db));
        var actual = modules.BuildStoredCards(db);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        var evidence = actual.Cards.SelectMany(c => c.Instances).SelectMany(i => i.Evidence)
            .Where(e => e.Source == "star-voyage/profiles").ToArray();
        if (staleParent)
            Assert.Empty(evidence);
        else
            Assert.Contains(evidence, e => e.Detail.Contains("Parent file: Launcher.cfg", StringComparison.Ordinal));
    }
}

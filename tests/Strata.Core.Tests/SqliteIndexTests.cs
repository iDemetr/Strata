using CORE.Indexing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SqliteIndexTests
{
    private static PathIndexDocument Document(ConfinedFixture fixture)
    {
        var root = fixture.PathFor("fictional");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        return new(1, [root],
        [
            new(root, true, null, time, false),
            new(Path.Combine(root, "Élan.lnk"), false, time, time, false, 42)
                { Metadata = new(null, null, "ShortcutUnsupported") },
            new(Path.Combine(root, "other.txt"), false, null, time, true, null)
        ], [new(root, "AccessDenied")], time);
    }

    [Fact]
    public void RoundTripSearchAndStatusPreserveObservations()
    {
        using var fixture = new ConfinedFixture();
        var path = fixture.FileAt("index.sqlite");
        var document = Document(fixture);
        PathIndex.WriteDatabase(path, document, null);
        var loaded = PathIndex.ReadDatabase(path, out var revision);
        Assert.False(string.IsNullOrEmpty(revision));
        Assert.Equal(document.Roots, loaded.Roots);
        Assert.Equal(document.Issues, loaded.Issues);
        Assert.Equal(document.Entries.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase), loaded.Entries);
        var found = PathIndex.SearchDatabase(path, "éLAN", IndexSearchMode.Name, out var issues);
        Assert.Equal(PathIndex.Search(document, "éLAN"), found);
        Assert.Equal(document.Issues, issues);
        Assert.Equal(PathIndex.Search(document, "fictional", IndexSearchMode.Path),
            PathIndex.SearchDatabase(path, "fictional", IndexSearchMode.Path, out _));
        var status = PathIndex.DatabaseStatus(path);
        Assert.Equal(3L, status.Count);
        Assert.Equal(1L, status.Stale);
        Assert.Empty(status.Header.Entries);
    }

    [Fact]
    public void UpdatesRequireCurrentRevisionAndRemoveMissingRows()
    {
        using var fixture = new ConfinedFixture();
        var path = fixture.FileAt("index.sqlite");
        var first = Document(fixture);
        PathIndex.WriteDatabase(path, first, null);
        var previous = PathIndex.ReadDatabase(path, out var revision);
        var updated = first with { Entries = [first.Entries[0], first.Entries[2] with { Stale = false }] };
        PathIndex.WriteDatabase(path, updated, revision, previous);
        Assert.Throws<IOException>(() => PathIndex.WriteDatabase(path, first, revision, previous));
        Assert.Throws<IOException>(() => PathIndex.WriteDatabase(path, first, null));
        var actual = PathIndex.ReadDatabase(path, out var nextRevision);
        Assert.NotEqual(revision, nextRevision);
        Assert.Equal(updated.Entries.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase), actual.Entries);
    }

    [Fact]
    public void RejectsForeignDatabaseAndExistingSidecar()
    {
        using var fixture = new ConfinedFixture();
        var path = fixture.FileAt("foreign.sqlite");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false
        }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Other (Value TEXT)";
            command.ExecuteNonQuery();
        }
        var original = File.ReadAllBytes(path);
        Assert.Throws<InvalidDataException>(() => PathIndex.ReadDatabase(path, out _));
        Assert.Throws<InvalidDataException>(() => PathIndex.WriteDatabase(path, Document(fixture), "invalid"));
        Assert.Equal(original, File.ReadAllBytes(path));
        var valid = fixture.FileAt("valid.sqlite");
        PathIndex.WriteDatabase(valid, Document(fixture), null);
        fixture.Write("valid.sqlite-wal", [1, 2, 3]);
        Assert.Throws<IOException>(() => PathIndex.ReadDatabase(valid, out _));
    }
}

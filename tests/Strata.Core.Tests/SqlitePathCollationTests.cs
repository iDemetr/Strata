using System.Text;
using CORE.Indexing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SqlitePathCollationTests
{
    [Fact]
    public void Utf8ComparisonMatchesOrdinalIgnoreCase()
    {
        string[] values =
        [
            "", "a", "A", "aa", "a.txt", "a\0b", "a\0B", "a\0", "é", "É", "e\u0301",
            "i", "I", "İ", "ı", "Ж", "ж", "Ω", "ω", "😀", "😁",
            "\U00010400", "\U00010428", "\uE000", new string('a', 3000),
            new string('A', 3000) + "b"
        ];
        foreach (var left in values)
        foreach (var right in values)
            AssertComparison(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
    }

    [Fact]
    public void MalformedUtf8ComparisonMatchesDecodedStrings()
    {
        byte[][] values =
        [
            [], [0x80], [0xFF], [0xC0, 0xAF], [0xE2, 0x82],
            [0xED, 0xA0, 0x80], [0xF0, 0x9F, 0x98, 0x80],
            [0x61, 0x00, 0xFF], Encoding.UTF8.GetBytes("\uFFFD")
        ];
        foreach (var left in values)
        foreach (var right in values)
            AssertComparison(left, right);
    }

    private static void AssertComparison(byte[] left, byte[] right)
    {
        var expected = StringComparer.OrdinalIgnoreCase.Compare(
            Encoding.UTF8.GetString(left), Encoding.UTF8.GetString(right));
        var actual = PathIndex.CompareSqlitePaths(left, right);
        Assert.Equal(Math.Sign(expected), Math.Sign(actual));
    }

    [Fact]
    public void ManagedCollationCanReadAndSeekDatabaseWrittenByCurrentCollation()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var root = fixture.PathFor("fictional");
        var time = DateTimeOffset.UnixEpoch.AddDays(10);
        string[] names = ["a", "a.txt", "é", "Ж", "Ω", "😀", "\U00010400"];
        var rows = names.Select(name => new IndexEntry(Path.Combine(root, name), false, time, time, false)).ToArray();
        PathIndex.WriteDatabase(db, new PathIndexDocument(1, [root], rows, [], time), null);

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        connection.CreateCollation("STRATA_PATH", (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a, b));
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Path FROM Entries ORDER BY Path";
        var actual = new List<string>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) actual.Add(reader.GetString(0));
        Assert.Equal(rows.Select(row => row.Path).OrderBy(path => path, StringComparer.OrdinalIgnoreCase), actual);

        command.CommandText = "SELECT Path FROM Entries WHERE Path = $path";
        command.Parameters.AddWithValue("$path", Path.Combine(root, "A.TXT"));
        Assert.Equal(Path.Combine(root, "a.txt"), command.ExecuteScalar());
    }
}

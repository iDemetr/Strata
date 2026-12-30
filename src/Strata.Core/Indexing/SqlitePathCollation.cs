using System.Text;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace CORE.Indexing;

public static partial class PathIndex
{
    private static void RegisterPathCollation(SqliteConnection connection)
    {
        var result = raw.sqlite3__create_collation_utf8(connection.Handle!, "STRATA_PATH", null,
            static (_, left, right) => CompareSqlitePaths(left, right));
        if (result != raw.SQLITE_OK)
            throw new InvalidOperationException($"Cannot register the index path collation (SQLite code {result}).");
    }

    internal static int CompareSqlitePaths(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        // UTF-8 decodes to at most one UTF-16 code unit per input byte.
        const int bufferLength = 512;
        if (left.Length > bufferLength || right.Length > bufferLength)
            return Paths.Compare(Encoding.UTF8.GetString(left), Encoding.UTF8.GetString(right));

        Span<char> leftChars = stackalloc char[bufferLength];
        Span<char> rightChars = stackalloc char[bufferLength];
        var leftLength = Encoding.UTF8.GetChars(left, leftChars);
        var rightLength = Encoding.UTF8.GetChars(right, rightChars);
        return MemoryExtensions.CompareTo(leftChars[..leftLength], rightChars[..rightLength],
            StringComparison.OrdinalIgnoreCase);
    }
}

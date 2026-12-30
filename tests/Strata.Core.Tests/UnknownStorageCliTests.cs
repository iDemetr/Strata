using System;
using System.IO;
using System.Text;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class UnknownStorageCliTests
{
    [Fact]
    public void UnknownCommandReadsSavedIndexWithoutChangingIt()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("collection");
        fixture.DirectoryAt("collection/A");
        fixture.Write("collection/A/blob.xyz", Encoding.UTF8.GetBytes("123456789"));
        fixture.Write("collection/blob.xyz", Encoding.UTF8.GetBytes("1234"));
        fixture.Write("collection/notes.txt", Encoding.UTF8.GetBytes("personal"));
        var index = fixture.FileAt("index.json");
        var scope = fixture.PathFor("collection");
        PathIndex.Refresh(index, [scope]);
        var before = File.ReadAllBytes(index);

        Assert.True(IndexCommands.Run(["index", "unknown", index, scope]));
        Assert.True(IndexCommands.Run(["index", "unknown", index, scope, "--limit", "1"]));
        Assert.Equal(before, File.ReadAllBytes(index));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("2147483648")]
    public void InvalidLimitIsRejectedBeforeOpeningIndex(string limit)
    {
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(
            ["index", "unknown", "unused", @"C:\fictional", "--limit", limit]));
    }

    [Fact]
    public void RelativeScopeIsRejectedBeforeOpeningIndex()
    {
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "unknown", "unused", "relative"]));
    }
}

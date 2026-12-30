using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexMetadataTests
{
    [Fact]
    public void MetadataValidationChecksFileKindAndExclusiveResults()
    {
        var pe = new ExecutableMetadata("Suite", null, "Suite.exe", "1.0", null);
        Assert.True(IndexMetadata.Valid(@"Q:\Fiction\Suite.exe", new(pe, null, null)));
        Assert.True(IndexMetadata.Valid(@"Q:\Fiction\Suite.exe", new(null, null, "PeEmpty")));
        Assert.True(IndexMetadata.Valid(@"Q:\Fiction\Suite.lnk", new(null, @"Q:\Fiction\Suite.exe", null)));
        Assert.True(IndexMetadata.Valid(@"Q:\Fiction\Suite.lnk", new(null, null, "ChangedDuringRead")));
        Assert.True(IndexMetadata.Valid(@"Q:\Fiction\notes.txt", null));
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\Suite.exe", new(pe, null, "PeEmpty")));
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\Suite.lnk", new(pe, null, null)));
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\notes.txt", new(null, null, "PeEmpty")));
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\Suite.exe", new(new(null, null, null, null, null), null, null)));
    }

    [Theory]
    [InlineData(@"\\server\share\Suite.exe")]
    [InlineData(@"\\?\Q:\Fiction\Suite.exe")]
    [InlineData(@"Q:\Fiction\..\Suite.exe")]
    [InlineData(@"Q:\Fiction\Suite.exe:stream")]
    [InlineData(@"Suite.exe")]
    [InlineData(@"Q:\Fiction\Suite.cmd")]
    [InlineData(@"Q:\Fiction\\Suite.exe")]
    public void ShortcutTargetsMustBeCanonicalLocalExecutables(string target)
    {
        Assert.False(IndexMetadata.IsLocalExecutable(target));
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\Suite.lnk", new(null, target, null)));
    }

    [Fact]
    public void PeFieldsAreBoundedAndSanitizedBeforePersistenceAndDisplay()
    {
        Assert.Equal("Acme Tools", ExecutableMetadata.Clean(" Acme\nTools "));
        Assert.Null(ExecutableMetadata.Clean("\r\n"));
        Assert.Equal(160, ExecutableMetadata.Clean(new string('x', 200))!.Length);
        var unsafePe = new ExecutableMetadata("Suite\nName", null, null, null, null);
        Assert.False(IndexMetadata.Valid(@"Q:\Fiction\Suite.exe", new(unsafePe, null, null)));
        Assert.Contains("Suite Name", unsafePe.Describe("Suite", @"Q:\Fiction\Suite.exe"));
    }
}

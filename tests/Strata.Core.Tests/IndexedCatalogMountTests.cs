using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedCatalogMountTests
{
    private const string Root = @"Q:\Fiction";
    private const string Alias = @"R:\Alias";
    private const string Folder = Root + @"\Editor";
    private const string Executable = Folder + @"\Editor.exe";
    private const string RawFolder = Alias + @"\Editor";
    private const string RawExecutable = RawFolder + @"\Editor.exe";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    private static readonly string Hash = new('A', 64);

    private static PathIndexDocument Index() => new(1, [Root],
        [new(Root, true, Epoch, Epoch, false), new(Folder, true, Epoch, Epoch, false),
            new(Executable, false, Epoch, Epoch, false)], [], Epoch)
    {
        AllVolumes = true,
        Topology = new(Epoch, [new("fiction-volume", [Root, Alias], Root, true, Epoch, null)], [])
    };

    private static CatalogEntry Copy(string folder) =>
        new(Guid.NewGuid(), folder, "Editor.exe", Hash, "Editor", null, null, [], true, false);

    [Fact]
    public void VerifiedAliasCopyRetainsRecordedPathAndJoinsCanonicalEvidence()
    {
        var copy = Copy(RawFolder);
        var proof = new IndexedIdentityProof(Executable, Hash, Epoch) { RecordedExecutablePath = RawExecutable };
        var package = new IndexedPackageRecord("editor", "Editor", "2.0", RawFolder,
            "FictionSource", Epoch, ["Registration"]);
        var report = IndexedCards.Build(Index(), catalog: new ProductCatalog([], [copy]),
            packages: [package], identityProofs: [proof]);
        var instance = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Equal("Verified", instance.State);
        Assert.Equal(RawFolder, instance.Path);
        Assert.Equal(Executable, instance.MainExecutable);
        Assert.Equal("2.0", Assert.Single(instance.SourceVersions).Version);
    }

    [Fact]
    public void CanonicalProofWithoutRecordedAliasCannotVerifyAliasCopy()
    {
        var report = IndexedCards.Build(Index(), catalog: new ProductCatalog([], [Copy(RawFolder)]),
            identityProofs: [new(Executable, Hash, Epoch)]);
        var instance = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Equal("IdentityNotReverified", instance.State);
        Assert.Null(instance.MainExecutable);
    }

    [Fact]
    public void SingleAliasProofDoesNotCoverNestedVolumeRedirection()
    {
        const string other = @"S:\Other";
        var index = Index();
        index = index with
        {
            Roots = [Root, other],
            Topology = new(Epoch, [.. index.Topology!.Volumes,
                new("other-volume", [other, Folder], other, true, Epoch, null)], []),
            Entries = [.. index.Entries, new(other, true, Epoch, Epoch, false),
                new(other + @"\Editor.exe", false, Epoch, Epoch, false)]
        };
        var proof = new IndexedIdentityProof(other + @"\Editor.exe", Hash, Epoch) { RecordedExecutablePath = RawExecutable };
        var report = IndexedCards.Build(index, catalog: new ProductCatalog([], [Copy(RawFolder)]),
            identityProofs: [proof]);
        var instance = Assert.Single(report.Cards, c => c.Kind == "CatalogCopy").Instances[0];
        Assert.Equal("IdentityNotReverified", instance.State);
        Assert.Null(instance.MainExecutable);
    }

    [Fact]
    public void AliasAndCanonicalCatalogEntriesCannotBothClaimTheSameExecutable()
    {
        var proof = new IndexedIdentityProof(Executable, Hash, Epoch) { RecordedExecutablePath = RawExecutable };
        var report = IndexedCards.Build(Index(), catalog: new ProductCatalog([], [Copy(RawFolder), Copy(Folder)]),
            identityProofs: [proof]);
        var copies = report.Cards.Where(c => c.Kind == "CatalogCopy").SelectMany(c => c.Instances).ToArray();
        Assert.Equal(2, copies.Length);
        Assert.All(copies, copy =>
        {
            Assert.Equal("IdentityNotReverified", copy.State);
            Assert.Null(copy.MainExecutable);
        });
    }
}
